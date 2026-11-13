using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Twelvefold.FunctionalAnalyzers.Helpers;

namespace Twelvefold.FunctionalAnalyzers.CodeFixes;

/// <summary>
/// Rewrites <c>task.Result</c>, <c>task.Wait()</c> and <c>task.GetAwaiter().GetResult()</c> to <c>await task</c>,
/// parenthesized when the result is used as a receiver. <c>Wait(timeout)</c> gets no fix.
/// Offered only inside an async method, local function or lambda: making a synchronous member async
/// changes its signature and every caller, which is not a safe automatic fix. Also not offered where the
/// compiler rejects the await (see <see cref="CompileCheck"/>), or where the await compiles but behaves
/// differently: a catch in the same function that looks at <c>AggregateException</c> (which <c>.Result</c> and
/// <c>.Wait()</c> throw and <c>await</c> doesn't), and a function that takes a lock that must be released on the
/// thread that took it (the code after an await can run on another thread).
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(BlockingTaskWaitCodeFixProvider))]
[Shared]
public sealed class BlockingTaskWaitCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(RuleIdentifiers.BlockingTaskWait);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var semanticModel = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || semanticModel is null)
        {
            return;
        }

        var node = root.FindNode(context.Span, getInnermostNodeForTie: true);
        if (node is ExpressionStatementSyntax statement)
        {
            node = statement.Expression;
        }

        if (!TryGetBlockingCall(node, out var blockingCall, out var taskExpression, out var throwsAggregate))
        {
            return;
        }

        if (StartsWithBinding(taskExpression))
        {
            return; // holder?.Task.Result: "await .Task" doesn't parse, and awaiting the whole access changes null handling
        }

        if (semanticModel.GetEnclosingSymbol(blockingCall.SpanStart, context.CancellationToken) is not IMethodSymbol { IsAsync: true })
        {
            return;
        }

        var functionNodes = FunctionNodes(blockingCall);
        if (UsesReferences(functionNodes, semanticModel, context.CancellationToken))
        {
            return; // a Span, ref local or ref return live across the new await only fails at emit (see CompileCheck)
        }

        if (TakesThreadAffineLock(functionNodes, semanticModel, context.CancellationToken))
        {
            return; // Monitor.Exit after the await can run on another thread and throw SynchronizationLockException
        }

        if (throwsAggregate && CatchSeesDifferentException(blockingCall, semanticModel, context.CancellationToken))
        {
            return; // .Result throws AggregateException, await throws the inner exception: a catch can match differently
        }

        var awaitExpression = SyntaxFactory.ParseExpression($"await {taskExpression.WithoutTrivia()}");
        if (NeedsParentheses(blockingCall))
        {
            awaitExpression = SyntaxFactory.ParenthesizedExpression(awaitExpression);
        }

        var changed = context.Document.WithSyntaxRoot(root.ReplaceNode(blockingCall, awaitExpression.WithTriviaFrom(blockingCall)));

        // C# forbids await in a lock body, a catch filter, an unsafe context and later query clauses, among others.
        if (await CompileCheck.AddsErrorsAsync(context.Document, changed, context.CancellationToken).ConfigureAwait(false))
        {
            return;
        }

        context.RegisterCodeFix(
            CodeAction.Create(
                title: "Await instead of blocking",
                createChangedDocument: _ => Task.FromResult(changed),
                equivalenceKey: nameof(BlockingTaskWaitCodeFixProvider)),
            context.Diagnostics);
    }

    /// <summary>
    /// await binds looser than member access, invocation and indexing, so "task.Result.IsRight" must become
    /// "(await task).IsRight", not "await task.IsRight".
    /// </summary>
    private static bool NeedsParentheses(ExpressionSyntax blockingCall) =>
        blockingCall.Parent switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.Expression == blockingCall,
            ConditionalAccessExpressionSyntax conditionalAccess => conditionalAccess.Expression == blockingCall,
            ElementAccessExpressionSyntax elementAccess => elementAccess.Expression == blockingCall,
            InvocationExpressionSyntax invocation => invocation.Expression == blockingCall,
            PostfixUnaryExpressionSyntax => true,
            _ => false,
        };

    /// <summary>
    /// True when the function (see <see cref="FunctionNodes"/>) holds anything by reference: a ref struct (Span and
    /// the like, including a foreach enumerator the compiler creates), a <c>ref</c> or <c>ref readonly</c> local,
    /// a ref conditional, or a call, property or indexer that returns by ref.
    /// None of these can be kept across an await (CS4007, CS9217, CS8178), and the compiler only reports that
    /// while emitting, which <see cref="CompileCheck"/> can't see. Rather than work out what is live across the
    /// new await, the fix stays out of any function that uses one.
    /// </summary>
    private static bool UsesReferences(IReadOnlyList<SyntaxNode> functionNodes, SemanticModel semanticModel, CancellationToken cancellationToken) =>
        functionNodes.Any(descendant =>
        {
            if (descendant is CommonForEachStatementSyntax forEach)
            {
                // foreach over a type whose GetEnumerator returns a ref struct keeps that enumerator alive.
                return semanticModel.GetForEachStatementInfo(forEach).GetEnumeratorMethod?.ReturnType.IsRefLikeType == true;
            }

            if (descendant is not ExpressionSyntax expression)
            {
                return false;
            }

            if (expression is RefTypeSyntax or RefExpressionSyntax)
            {
                // ref var x = ref …, ref readonly var x = …, foreach (ref var x in …), and a ref conditional
                // "c ? ref a : ref b": an await in the same expression is CS8325, also reported only at emit.
                return true;
            }

            var typeInfo = semanticModel.GetTypeInfo(expression, cancellationToken);
            if (typeInfo.Type?.IsRefLikeType == true || typeInfo.ConvertedType?.IsRefLikeType == true)
            {
                return true;
            }

            return semanticModel.GetSymbolInfo(expression, cancellationToken).Symbol switch
            {
                IMethodSymbol method => method.ReturnsByRef || method.ReturnsByRefReadonly,
                IPropertySymbol property => property.ReturnsByRef || property.ReturnsByRefReadonly,
                _ => false,
            };
        });

    /// <summary>
    /// The nodes of the function around <paramref name="node"/>. Top-level statements count as one function, the
    /// whole file. A nested lambda or local function (or, for top-level code, a type declared in the file) is its
    /// own function and is left out: nothing inside it is live across an await out here.
    /// </summary>
    private static IReadOnlyList<SyntaxNode> FunctionNodes(SyntaxNode node)
    {
        var function = node.Ancestors().FirstOrDefault(ancestor => ancestor
            is AnonymousFunctionExpressionSyntax
            or LocalFunctionStatementSyntax
            or BaseMethodDeclarationSyntax
            or AccessorDeclarationSyntax
            or CompilationUnitSyntax);

        return function is null
            ? Array.Empty<SyntaxNode>()
            : function.DescendantNodes(child => child == function || child
                is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or BaseTypeDeclarationSyntax))
                .ToList();
    }

    /// <summary>
    /// True when the function calls a lock API whose release must happen on the thread that took the lock:
    /// Monitor, Mutex (also through a WaitHandle, WaitAll or WaitAny), ReaderWriterLock, ReaderWriterLockSlim,
    /// SpinLock and System.Threading.Lock. The compiler only
    /// rejects await inside a <c>lock</c> statement; the hand-written forms compile and then fail at run time.
    /// </summary>
    private static bool TakesThreadAffineLock(IReadOnlyList<SyntaxNode> functionNodes, SemanticModel semanticModel, CancellationToken cancellationToken) =>
        functionNodes.OfType<InvocationExpressionSyntax>().Any(invocation =>
        {
            if (semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method)
            {
                return false;
            }

            var name = method.Name;
            switch (method.ContainingType?.ToDisplayString())
            {
                case "System.Threading.Monitor":
                case "System.Threading.SpinLock":
                    return name is "Enter" or "TryEnter";
                case "System.Threading.Lock":
                    return name is "Enter" or "TryEnter" or "EnterScope";
                case "System.Threading.ReaderWriterLockSlim":
                    return name.StartsWith("Enter", StringComparison.Ordinal) || name.StartsWith("TryEnter", StringComparison.Ordinal);
                case "System.Threading.ReaderWriterLock":
                    return name.StartsWith("Acquire", StringComparison.Ordinal) || name is "UpgradeToWriterLock" or "RestoreLock";
                case "System.Threading.WaitHandle":
                    // Only a Mutex is owned by a thread. WaitOne is declared on WaitHandle, so the receiver's static
                    // type decides: a Mutex, or a plain WaitHandle that may hold one. WaitAll, WaitAny and
                    // SignalAndWait can acquire a Mutex among their handles.
                    return name is "WaitAll" or "WaitAny" or "SignalAndWait"
                        || (name == "WaitOne"
                            && invocation.Expression is MemberAccessExpressionSyntax memberAccess
                            && MayBeMutex(semanticModel.GetTypeInfo(memberAccess.Expression, cancellationToken).Type));
                default:
                    return false;
            }
        });

    private static bool MayBeMutex(ITypeSymbol? type) =>
        type?.ToDisplayString() == "System.Threading.WaitHandle" || IsMutex(type);

    private static bool IsMutex(ITypeSymbol? type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.ToDisplayString() == "System.Threading.Mutex")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when the call sits in the <c>try</c> block of a try statement, in the same function, with a catch
    /// that can behave differently once <c>AggregateException</c> becomes the inner exception: one that catches a
    /// type other than <c>Exception</c> (<c>catch (TimeoutException)</c> starts matching, <c>catch
    /// (AggregateException)</c> stops), has a filter, reads its exception variable (a type test, the message, a
    /// log call all see a different object) or refers to <c>AggregateException</c>. Only a catch-all that never
    /// looks at the exception (<c>catch</c>, <c>catch (Exception)</c>) runs the same after the fix.
    /// </summary>
    private static bool CatchSeesDifferentException(SyntaxNode call, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        foreach (var ancestor in call.Ancestors())
        {
            switch (ancestor)
            {
                case AnonymousFunctionExpressionSyntax:
                case LocalFunctionStatementSyntax:
                case MemberDeclarationSyntax when ancestor is not GlobalStatementSyntax:
                    return false;
                case TryStatementSyntax tryStatement when tryStatement.Block.Span.Contains(call.Span)
                    && tryStatement.Catches.Any(catchClause => CatchesDifferently(catchClause, semanticModel, cancellationToken)):
                    return true;
            }
        }

        return false;
    }

    private static bool CatchesDifferently(CatchClauseSyntax catchClause, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        if (catchClause.Filter is not null)
        {
            return true;
        }

        if (catchClause.Declaration is { } declaration)
        {
            if (semanticModel.GetTypeInfo(declaration.Type, cancellationToken).Type?.ToDisplayString() != "System.Exception")
            {
                return true;
            }

            var variable = semanticModel.GetDeclaredSymbol(declaration, cancellationToken);
            if (variable is not null && catchClause.Block.DescendantNodes().OfType<IdentifierNameSyntax>().Any(name =>
                SymbolEqualityComparer.Default.Equals(semanticModel.GetSymbolInfo(name, cancellationToken).Symbol, variable)))
            {
                return true;
            }
        }

        return MentionsAggregateException(catchClause, semanticModel, cancellationToken);
    }

    private static bool MentionsAggregateException(CatchClauseSyntax catchClause, SemanticModel semanticModel, CancellationToken cancellationToken) =>
        catchClause.DescendantNodes().Any(node =>
            node is ExpressionSyntax
            && semanticModel.GetSymbolInfo(node, cancellationToken).Symbol switch
            {
                INamedTypeSymbol type => IsAggregateException(type),
                IPropertySymbol { Name: "InnerException" } property => property.ContainingType?.ToDisplayString() == "System.Exception",
                { ContainingType: { } containing } => IsAggregateException(containing),
                _ => false,
            });

    private static bool IsAggregateException(ITypeSymbol type) => type.ToDisplayString() == "System.AggregateException";

    /// <summary>True when the expression's leftmost part is a ?. member or element binding (looking through ! and parentheses).</summary>
    private static bool StartsWithBinding(ExpressionSyntax expression)
    {
        while (true)
        {
            switch (expression)
            {
                case MemberBindingExpressionSyntax:
                case ElementBindingExpressionSyntax:
                    return true;
                case MemberAccessExpressionSyntax memberAccess:
                    expression = memberAccess.Expression;
                    continue;
                case InvocationExpressionSyntax invocation:
                    expression = invocation.Expression;
                    continue;
                case ElementAccessExpressionSyntax elementAccess:
                    expression = elementAccess.Expression;
                    continue;
                case PostfixUnaryExpressionSyntax postfix:
                    expression = postfix.Operand;
                    continue;
                case ParenthesizedExpressionSyntax parenthesized:
                    expression = parenthesized.Expression;
                    continue;
                default:
                    return false;
            }
        }
    }

    /// <param name="throwsAggregate">True for <c>.Result</c> and <c>.Wait()</c>, which wrap a failure in
    /// <c>AggregateException</c>; <c>GetAwaiter().GetResult()</c> throws the inner exception, as await does.</param>
    private static bool TryGetBlockingCall(
        SyntaxNode node,
        out ExpressionSyntax blockingCall,
        out ExpressionSyntax taskExpression,
        out bool throwsAggregate)
    {
        throwsAggregate = true;
        switch (node)
        {
            // task.Result
            case MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Result" } result:
                blockingCall = result;
                taskExpression = result.Expression;
                return true;

            // task.Wait(). Wait(timeout) returns bool and has no await equivalent, so it gets no fix.
            case InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Wait" } wait,
                ArgumentList.Arguments.Count: 0,
            } waitCall:
                blockingCall = waitCall;
                taskExpression = wait.Expression;
                return true;

            // task.GetAwaiter().GetResult()
            case InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax
                {
                    Name.Identifier.ValueText: "GetResult",
                    Expression: InvocationExpressionSyntax
                    {
                        Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetAwaiter" } getAwaiter,
                    },
                },
            } getResultCall:
                blockingCall = getResultCall;
                taskExpression = getAwaiter.Expression;
                throwsAggregate = false;
                return true;

            default:
                blockingCall = null!;
                taskExpression = null!;
                return false;
        }
    }
}
