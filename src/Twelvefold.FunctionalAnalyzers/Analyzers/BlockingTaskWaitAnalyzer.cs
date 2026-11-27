using System.Collections.Immutable;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;
using Twelvefold.FunctionalAnalyzers.Helpers;

namespace Twelvefold.FunctionalAnalyzers.Analyzers;

/// <summary>
/// Reports blocking on a Task or ValueTask whose result is a LanguageExt type or is built from one (an array, a
/// tuple, a generic type with one among its type arguments): reading <c>Result</c> (member access,
/// <c>?.</c> or a property pattern), calling <c>Task.Wait</c>, or <c>GetResult()</c> on the task's awaiter (also after
/// <c>ConfigureAwait</c>). Calls are matched by the symbol they bind to, so a user's own method named Wait isn't
/// reported, and a Task subclass and a type parameter constrained to a task are. Inside a Task subclass,
/// <c>Result</c> and <c>Wait()</c> without <c>this.</c> count too. Wait and GetResult count only when called (a
/// method group doesn't block).
/// GetResult on a task's awaiter counts wherever the awaiter comes from. Inside a custom awaiter, forwarding to a
/// finished task is reported too: telling which of its tasks has finished needs flow analysis this rule doesn't do,
/// and an exemption added later reports in fewer places, which isn't a breaking change. Plain tasks are left to
/// general-purpose analyzers such as VSTHRD002.
/// <para>
/// Not reported: inside <c>nameof</c>, inside an expression tree (it describes the call and never runs it; a query
/// over <c>IQueryable</c> is one too), and on a <c>ContinueWith</c> callback's own task parameter, which has already
/// finished, however it is read. The squiggle covers only the blocking part (<c>.Result</c>, <c>.Wait()</c>,
/// <c>.GetAwaiter().GetResult()</c>), not the receiver.
/// </para>
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class BlockingTaskWaitAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DiagnosticDescriptors.BlockingTaskWait);

    public override void Initialize(AnalysisContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterSyntaxNodeAction(
            AnalyzeName,
            SyntaxKind.SimpleMemberAccessExpression,
            SyntaxKind.MemberBindingExpression,
            SyntaxKind.Subpattern,
            SyntaxKind.IdentifierName);
    }

    private static void AnalyzeName(SyntaxNodeAnalysisContext context)
    {
        var name = context.Node switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.Name,
            MemberBindingExpressionSyntax binding => binding.Name,
            SubpatternSyntax subpattern => FirstPatternName(subpattern),
            // A name with nothing in front of it. The name after a dot belongs to the access around it.
            IdentifierNameSyntax identifier when !FollowsDot(identifier) => identifier,
            _ => null,
        };

        if (name is null || name.Identifier.ValueText is not ("Result" or "Wait" or "GetResult"))
        {
            return; // most names: skip before asking the semantic model
        }

        var isCall = context.Node.Parent is InvocationExpressionSyntax call && call.Expression == context.Node;
        if (name.Identifier.ValueText != "Result" && !isCall)
        {
            return; // "Action a = task.Wait;" converts a method group; nothing runs yet
        }

        var semanticModel = context.SemanticModel;
        var cancellationToken = context.CancellationToken;
        var symbol = semanticModel.GetSymbolInfo(name, cancellationToken).Symbol;
        var blocks = symbol switch
        {
            IPropertySymbol property => IsTaskResult(property),
            IMethodSymbol { Name: "Wait" } wait => IsTaskWait(wait),
            IMethodSymbol { Name: "GetResult" } getResult => IsAwaiterGetResult(getResult),
            _ => false,
        };

        if (!blocks)
        {
            return;
        }

        var receiver = context.Node switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.Expression,
            MemberBindingExpressionSyntax binding => ConditionalReceiver(binding),
            SubpatternSyntax subpattern => PatternInput(subpattern),
            _ => null,
        };

        // "Result" or "Wait()" on its own counts when it reads this object, inside a Task subclass. Elsewhere a bare
        // name is something else: the left end of "Result.IsSome" in a property pattern, for example.
        var receiverType = context.Node is IdentifierNameSyntax
            ? ImplicitThisType(isCall ? context.Node.Parent! : context.Node, semanticModel, cancellationToken)
            : receiver is null ? null : semanticModel.GetTypeInfo(receiver, cancellationToken).Type;
        if (context.Node is IdentifierNameSyntax && receiverType is null)
        {
            return;
        }

        // Task.Wait is declared on the non-generic Task, so the receiver says what the task's result is.
        if (symbol is IMethodSymbol { Name: "Wait" } && !IsLanguageExtTask(receiverType))
        {
            return;
        }

        var taskReceiver = symbol is IMethodSymbol { Name: "GetResult" }
            ? AwaiterReceiver(receiver, semanticModel, cancellationToken)
            : receiver;

        if (IsInsideNameof(context.Node, semanticModel, cancellationToken)
            || IsInsideExpressionTree(context.Node, semanticModel, cancellationToken)
            || IsContinueWithAntecedent(taskReceiver, semanticModel, cancellationToken))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.BlockingTaskWait, Location(context.Node, name, receiver)));
    }

    private static bool FollowsDot(IdentifierNameSyntax identifier) =>
        identifier.Parent switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.Name == identifier,
            MemberBindingExpressionSyntax => true,
            _ => false,
        };

    /// <summary>
    /// The type of <c>this</c> when a member is used without a receiver (<c>Result</c>, <c>Wait()</c>); otherwise
    /// null. The compiler says which object a bare name reads: this one, a pattern's input, or an object
    /// initializer's new object.
    /// </summary>
    private static ITypeSymbol? ImplicitThisType(SyntaxNode node, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        var instance = semanticModel.GetOperation(node, cancellationToken) switch
        {
            IMemberReferenceOperation reference => reference.Instance,
            IInvocationOperation invocation => invocation.Instance,
            _ => null,
        };

        return instance is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } self
            ? self.Type
            : null;
    }

    /// <summary><c>Task&lt;T&gt;.Result</c> or <c>ValueTask&lt;T&gt;.Result</c> where T is or holds a LanguageExt type.</summary>
    private static bool IsTaskResult(IPropertySymbol property) =>
        property.Name == "Result"
        && FunctionalTypeInspector.TryUnwrapTaskLike(property.ContainingType, out _, out var result)
        && FunctionalTypeInspector.HoldsLanguageExtType(result);

    /// <summary>Any overload of <c>System.Threading.Tasks.Task.Wait</c>.</summary>
    private static bool IsTaskWait(IMethodSymbol method) =>
        method.ContainingType is { Name: "Task", Arity: 0 } task
        && task.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks";

    /// <summary>
    /// True when the receiver of <c>Wait</c> is a task of a LanguageExt type: the type itself, one of its base types
    /// (a Task subclass), or for a type parameter one of its constraints (<c>T : Task&lt;Option&lt;int&gt;&gt;</c>,
    /// also through <c>U : T</c>).
    /// </summary>
    private static bool IsLanguageExtTask(ITypeSymbol? type, HashSet<ITypeParameterSymbol>? visited = null)
    {
        if (type is ITypeParameterSymbol typeParameter)
        {
            // Each type parameter is looked at once. That ends a circle of constraints (code that doesn't
            // compile), and it keeps the walk linear where type parameters are constrained to each other in
            // many ways: without it every path through them is walked, for every call.
            visited ??= new HashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default);
            return visited.Add(typeParameter)
                && typeParameter.ConstraintTypes.Any(constraint => IsLanguageExtTask(constraint, visited));
        }

        for (; type is not null; type = type.BaseType)
        {
            if (FunctionalTypeInspector.TryUnwrapTaskLike(type, out _, out var result))
            {
                return FunctionalTypeInspector.HoldsLanguageExtType(result);
            }
        }

        return false;
    }

    /// <summary>
    /// <c>GetResult</c> on the awaiter of a task of a LanguageExt type: TaskAwaiter&lt;T&gt;, ValueTaskAwaiter&lt;T&gt;,
    /// or the awaiter nested in ConfiguredTaskAwaitable&lt;T&gt; / ConfiguredValueTaskAwaitable&lt;T&gt;.
    /// </summary>
    private static bool IsAwaiterGetResult(IMethodSymbol method)
    {
        var awaiter = method.ContainingType;
        if (awaiter?.ContainingNamespace?.ToDisplayString() != "System.Runtime.CompilerServices")
        {
            return false;
        }

        var generic = awaiter.MetadataName is "TaskAwaiter`1" or "ValueTaskAwaiter`1"
            ? awaiter
            : awaiter.ContainingType is { MetadataName: "ConfiguredTaskAwaitable`1" or "ConfiguredValueTaskAwaitable`1" } configured
                ? configured
                : null;

        return generic is not null && FunctionalTypeInspector.HoldsLanguageExtType(generic.TypeArguments[0]);
    }

    /// <summary>
    /// The task behind an awaiter: for <c>x.GetAwaiter().GetResult()</c> and
    /// <c>x.ConfigureAwait(false).GetAwaiter().GetResult()</c> the <c>x</c> (with <c>?.</c>, the <c>x</c> in front of
    /// it); for an awaiter that comes from anywhere else, nothing.
    /// </summary>
    private static ExpressionSyntax? AwaiterReceiver(ExpressionSyntax? receiver, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        var task = CallReceiver(receiver, "GetAwaiter");
        var configured = Unwrap(task);
        return CallReceiver(configured, "ConfigureAwait") is { } inner
            && semanticModel.GetSymbolInfo(configured!, cancellationToken).Symbol is IMethodSymbol { ContainingType: { } declaring }
            && FunctionalTypeInspector.IsTaskWrapper(declaring)
                ? inner
                : task;
    }

    /// <summary>For <c>x.Name(…)</c> the <c>x</c>, and for <c>x?.Name(…)</c> the <c>x</c> of the <c>?.</c>.</summary>
    private static ExpressionSyntax? CallReceiver(ExpressionSyntax? call, string name) =>
        Unwrap(call) switch
        {
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax memberAccess }
                when memberAccess.Name.Identifier.ValueText == name => memberAccess.Expression,
            InvocationExpressionSyntax { Expression: MemberBindingExpressionSyntax binding }
                when binding.Name.Identifier.ValueText == name => ConditionalReceiver(binding),
            _ => null,
        };

    /// <summary>
    /// Where <c>.GetAwaiter()</c> starts when <paramref name="receiver"/> is that call: its dot. Not through parentheses
    /// or <c>!</c>, so the squiggle on <c>(t.GetAwaiter()).GetResult()</c> doesn't cross the parenthesis.
    /// </summary>
    private static int? GetAwaiterStart(ExpressionSyntax? receiver) =>
        receiver switch
        {
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetAwaiter" } getAwaiter } =>
                getAwaiter.OperatorToken.SpanStart,
            InvocationExpressionSyntax { Expression: MemberBindingExpressionSyntax { Name.Identifier.ValueText: "GetAwaiter" } binding } =>
                binding.SpanStart,
            _ => null,
        };

    /// <summary>Looks through parentheses and the null-forgiving <c>!</c>.</summary>
    private static ExpressionSyntax? Unwrap(ExpressionSyntax? expression)
    {
        while (true)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    expression = parenthesized.Expression;
                    continue;
                case PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                    expression = postfix.Operand;
                    continue;
                default:
                    return expression;
            }
        }
    }

    /// <summary>
    /// For the binding <c>.Result</c> in <c>t?.Result</c>, the <c>t</c>: the left side of the <c>?.</c> whose right
    /// side starts with this binding's dot. <c>?</c> and <c>.</c> are two tokens, so white space or a line break
    /// between them makes no difference.
    /// </summary>
    private static ExpressionSyntax? ConditionalReceiver(MemberBindingExpressionSyntax binding)
    {
        foreach (var conditional in binding.Ancestors().OfType<ConditionalAccessExpressionSyntax>())
        {
            if (conditional.WhenNotNull.GetFirstToken() == binding.OperatorToken)
            {
                return conditional.Expression;
            }
        }

        return null;
    }

    /// <summary>
    /// The expression a property pattern is matched against: the <c>d</c> in <c>d is { Result: … }</c>,
    /// <c>d is not { … }</c>, <c>d switch { { Result: … } => … }</c> and <c>switch (d) { case { Result: … }: }</c>.
    /// Null for a pattern nested in another one, whose input is a member of the outer value and has no expression.
    /// </summary>
    private static ExpressionSyntax? PatternInput(SubpatternSyntax subpattern)
    {
        if (subpattern.Parent is not PropertyPatternClauseSyntax { Parent: RecursivePatternSyntax recursive })
        {
            return null;
        }

        PatternSyntax pattern = recursive;
        while (pattern.Parent is UnaryPatternSyntax or BinaryPatternSyntax or ParenthesizedPatternSyntax)
        {
            pattern = (PatternSyntax)pattern.Parent;
        }

        return pattern.Parent switch
        {
            IsPatternExpressionSyntax isPattern => isPattern.Expression,
            SwitchExpressionArmSyntax { Parent: SwitchExpressionSyntax switchExpression } => switchExpression.GoverningExpression,
            CasePatternSwitchLabelSyntax { Parent: SwitchSectionSyntax { Parent: SwitchStatementSyntax switchStatement } } => switchStatement.Expression,
            _ => null,
        };
    }

    /// <summary><c>Result</c> in <c>{ Result: … }</c> or <c>{ Result.IsSome: … }</c>.</summary>
    private static SimpleNameSyntax? FirstPatternName(SubpatternSyntax subpattern)
    {
        ExpressionSyntax? expression = subpattern.ExpressionColon?.Expression ?? subpattern.NameColon?.Name;
        while (expression is MemberAccessExpressionSyntax memberAccess)
        {
            expression = memberAccess.Expression;
        }

        return expression as SimpleNameSyntax;
    }

    /// <summary>
    /// The blocking part only: from the dot of <c>.Result</c>, <c>.Wait(…)</c> or <c>.GetAwaiter()</c> (for
    /// <c>.GetAwaiter().GetResult()</c>) to the end of the access or call. A property pattern's <c>Result</c> is the
    /// name alone.
    /// </summary>
    private static Location Location(SyntaxNode node, SimpleNameSyntax name, ExpressionSyntax? receiver)
    {
        if (node is SubpatternSyntax)
        {
            return name.GetLocation();
        }

        var dot = node is MemberAccessExpressionSyntax memberAccess ? memberAccess.OperatorToken.SpanStart : node.SpanStart;
        var start = name.Identifier.ValueText == "GetResult" ? GetAwaiterStart(receiver) ?? dot : dot;
        var end = node.Parent is InvocationExpressionSyntax invocation && invocation.Expression == node
            ? invocation.Span.End
            : node.Span.End;

        return Microsoft.CodeAnalysis.Location.Create(node.SyntaxTree, TextSpan.FromBounds(start, end));
    }

    private static bool IsInsideNameof(SyntaxNode node, SemanticModel semanticModel, CancellationToken cancellationToken) =>
        node.Ancestors().OfType<InvocationExpressionSyntax>().Any(invocation =>
            invocation.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" }
            && semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol is null);

    /// <summary>
    /// True inside a function the compiler turns into an expression tree. The operation tree is asked, not the
    /// syntax: a query clause over <c>IQueryable</c> (<c>from t in q select t.Result</c>) becomes such a function
    /// with no lambda written anywhere.
    /// </summary>
    private static bool IsInsideExpressionTree(SyntaxNode node, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        IOperation? operation = null;
        for (var current = node; current is not null && operation is null; current = current.Parent)
        {
            operation = semanticModel.GetOperation(current, cancellationToken);
        }

        for (; operation is not null; operation = operation.Parent)
        {
            if (operation is IAnonymousFunctionOperation
                && operation.Parent?.Type is INamedTypeSymbol converted
                && IsExpressionType(converted))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsExpressionType(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.Name is "Expression" or "LambdaExpression"
                && current.ContainingNamespace?.ToDisplayString() == "System.Linq.Expressions")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True for the first parameter of a lambda passed to <c>Task.ContinueWith</c>: the antecedent task, which has
    /// finished by the time the callback runs, so reading its result doesn't block.
    /// </summary>
    private static bool IsContinueWithAntecedent(ExpressionSyntax? receiver, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        if (receiver is null || semanticModel.GetSymbolInfo(receiver, cancellationToken).Symbol is not IParameterSymbol { Ordinal: 0 } parameter
            || parameter.ContainingSymbol is not IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } lambdaSymbol)
        {
            return false;
        }

        // Up from the lambda to the argument it ends up in: through parentheses, casts and a delegate creation
        // ("new Func<Task<T>, T>(done => done.Result)"). The argument has to be the continuation, the first
        // parameter of every ContinueWith overload. A lambda passed as the state object is a delegate like any
        // other: whoever calls it can hand it a task that hasn't finished.
        var lambda = lambdaSymbol.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken);
        var operation = lambda is null || lambda.SyntaxTree != semanticModel.SyntaxTree ? null : semanticModel.GetOperation(lambda, cancellationToken);
        while (operation is IAnonymousFunctionOperation or IDelegateCreationOperation or IConversionOperation or IParenthesizedOperation)
        {
            operation = operation.Parent;
        }

        return operation is IArgumentOperation { Parameter.Ordinal: 0, Parent: IInvocationOperation { TargetMethod: { Name: "ContinueWith" } continueWith } }
            && continueWith.ContainingType is { Name: "Task" } task
            && task.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks";
    }
}
