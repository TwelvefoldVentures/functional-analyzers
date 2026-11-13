using System.Collections.Immutable;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Twelvefold.FunctionalAnalyzers.Helpers;

namespace Twelvefold.FunctionalAnalyzers.Analyzers;

/// <summary>
/// Reports blocking on a Task or ValueTask whose result is a LanguageExt type: reading <c>Result</c> (member access,
/// <c>?.</c> or a property pattern), calling <c>Task.Wait</c>, or <c>GetResult()</c> on the task's awaiter (also after
/// <c>ConfigureAwait</c>). Calls are matched by the symbol they bind to, so a user's own method named Wait isn't
/// reported and a Task subclass is. Wait and GetResult count only when called (a method group doesn't block).
/// GetResult on a task's awaiter counts wherever the awaiter comes from. One exception: inside a custom awaiter's own
/// GetResult, blocking on the awaiter's own task (or its stored awaiter) isn't reported, since the compiler calls
/// that method only after that task has finished. Any other task there is reported. Plain tasks are left to
/// general-purpose analyzers such as VSTHRD002.
/// <para>
/// Not reported: inside <c>nameof</c>, inside an expression tree (it describes the call and never runs it), and on a
/// <c>ContinueWith</c> callback's own task parameter, which has already finished. The squiggle covers only the
/// blocking part (<c>.Result</c>, <c>.Wait()</c>, <c>.GetAwaiter().GetResult()</c>), not the receiver.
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
            SyntaxKind.Subpattern);
    }

    private static void AnalyzeName(SyntaxNodeAnalysisContext context)
    {
        var (name, receiver) = context.Node switch
        {
            MemberAccessExpressionSyntax memberAccess => (memberAccess.Name, (ExpressionSyntax?)memberAccess.Expression),
            MemberBindingExpressionSyntax binding => (binding.Name, ConditionalReceiver(binding)),
            SubpatternSyntax subpattern => (FirstPatternName(subpattern), null),
            _ => (null, null),
        };

        if (name is null || name.Identifier.ValueText is not ("Result" or "Wait" or "GetResult"))
        {
            return; // most member accesses: skip before asking the semantic model
        }

        var isCall = context.Node.Parent is InvocationExpressionSyntax call && call.Expression == context.Node;
        if (name.Identifier.ValueText != "Result" && !isCall)
        {
            return; // "Action a = task.Wait;" converts a method group; nothing runs yet
        }

        var semanticModel = context.SemanticModel;
        var cancellationToken = context.CancellationToken;
        var symbol = semanticModel.GetSymbolInfo(name, cancellationToken).Symbol;
        var (blocks, taskReceiver) = symbol switch
        {
            IPropertySymbol property => (IsTaskResult(property), receiver),
            IMethodSymbol { Name: "Wait" } wait => (IsTaskWait(wait) && IsLanguageExtTask(receiver, semanticModel, cancellationToken), receiver),
            IMethodSymbol { Name: "GetResult" } getResult => (IsAwaiterGetResult(getResult), AwaiterReceiver(receiver)),
            _ => (false, null),
        };

        if (!blocks
            || IsCustomAwaitersOwnTask(taskReceiver ?? receiver, context.Node, semanticModel, cancellationToken)
            || IsInsideNameof(context.Node, semanticModel, cancellationToken)
            || IsInsideExpressionTree(context.Node, semanticModel, cancellationToken)
            || IsContinueWithAntecedent(taskReceiver, semanticModel, cancellationToken))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.BlockingTaskWait, Location(context.Node, name, receiver)));
    }

    /// <summary><c>Task&lt;T&gt;.Result</c> or <c>ValueTask&lt;T&gt;.Result</c> where T is a LanguageExt type.</summary>
    private static bool IsTaskResult(IPropertySymbol property) =>
        property.Name == "Result"
        && FunctionalTypeInspector.TryUnwrapTaskLike(property.ContainingType, out _, out var result)
        && FunctionalTypeInspector.IsAnyLanguageExtType(result);

    /// <summary>Any overload of <c>System.Threading.Tasks.Task.Wait</c>.</summary>
    private static bool IsTaskWait(IMethodSymbol method) =>
        method.ContainingType is { Name: "Task", Arity: 0 } task
        && task.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks";

    private static bool IsLanguageExtTask(ExpressionSyntax? receiver, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        for (var type = receiver is null ? null : semanticModel.GetTypeInfo(receiver, cancellationToken).Type; type is not null; type = type.BaseType)
        {
            if (FunctionalTypeInspector.TryUnwrapTaskLike(type, out _, out var result))
            {
                return FunctionalTypeInspector.IsAnyLanguageExtType(result);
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

        return generic is not null && FunctionalTypeInspector.IsAnyLanguageExtType(generic.TypeArguments[0]);
    }

    /// <summary>
    /// For <c>x.GetAwaiter().GetResult()</c> the <c>x</c>, and for <c>x?.GetAwaiter().GetResult()</c> the <c>x</c> of the
    /// <c>?.</c>; for an awaiter that comes from anywhere else, nothing.
    /// </summary>
    private static ExpressionSyntax? AwaiterReceiver(ExpressionSyntax? receiver) =>
        Unwrap(receiver) switch
        {
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetAwaiter" } getAwaiter } =>
                getAwaiter.Expression,
            InvocationExpressionSyntax { Expression: MemberBindingExpressionSyntax { Name.Identifier.ValueText: "GetAwaiter" } binding } =>
                ConditionalReceiver(binding),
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

    /// <summary>
    /// True when <paramref name="target"/> (the task blocked on, or a stored awaiter) is an instance field or property
    /// of a custom awaiter, read inside that awaiter's own GetResult. A custom awaiter is a type that implements
    /// INotifyCompletion; the compiler calls its GetResult only once the operation it wraps has finished, so blocking
    /// on that operation there doesn't wait. A different task in the same method can still block and is reported.
    /// </summary>
    private static bool IsCustomAwaitersOwnTask(ExpressionSyntax? target, SyntaxNode node, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        if (semanticModel.GetEnclosingSymbol(node.SpanStart, cancellationToken) is not IMethodSymbol { Name: "GetResult", ContainingType: { } awaiter }
            || !awaiter.AllInterfaces.Any(i =>
                i.Name is "INotifyCompletion" or "ICriticalNotifyCompletion"
                && i.ContainingNamespace?.ToDisplayString() == "System.Runtime.CompilerServices"))
        {
            return false;
        }

        ExpressionSyntax? member = Unwrap(target) switch
        {
            IdentifierNameSyntax identifier => identifier,
            MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } thisAccess => thisAccess,
            _ => null,
        };

        var symbol = member is null ? null : semanticModel.GetSymbolInfo(member, cancellationToken).Symbol;
        return symbol is IFieldSymbol { IsStatic: false } or IPropertySymbol { IsStatic: false }
            && SymbolEqualityComparer.Default.Equals(symbol.ContainingType.OriginalDefinition, awaiter.OriginalDefinition);
    }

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

    /// <summary>For the binding <c>.Result</c> in <c>t?.Result</c>, the <c>t</c>.</summary>
    private static ExpressionSyntax? ConditionalReceiver(MemberBindingExpressionSyntax binding)
    {
        foreach (var conditional in binding.Ancestors().OfType<ConditionalAccessExpressionSyntax>())
        {
            if (conditional.OperatorToken.Span.End == binding.SpanStart)
            {
                return conditional.Expression;
            }
        }

        return null;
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

    private static bool IsInsideExpressionTree(SyntaxNode node, SemanticModel semanticModel, CancellationToken cancellationToken) =>
        node.Ancestors().OfType<AnonymousFunctionExpressionSyntax>().Any(lambda =>
            semanticModel.GetTypeInfo(lambda, cancellationToken).ConvertedType is INamedTypeSymbol converted
            && IsExpressionType(converted));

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

        var lambda = lambdaSymbol.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken);
        var argument = lambda?.Parent;
        while (argument is ParenthesizedExpressionSyntax or CastExpressionSyntax)
        {
            argument = argument.Parent;
        }

        return argument is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax invocation }
            && semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol { Name: "ContinueWith" } continueWith
            && continueWith.ContainingType is { Name: "Task" } task
            && task.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks";
    }
}
