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
/// changes its signature and every caller, which is not a safe automatic fix.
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

        if (!TryGetBlockingCall(node, out var blockingCall, out var taskExpression))
        {
            return;
        }

        if (!AwaitAllowedAt(blockingCall))
        {
            return; // lock body, catch filter, unsafe block or a later query clause: C# rejects await there
        }

        if (StartsWithBinding(taskExpression))
        {
            return; // holder?.Task.Result: "await .Task" doesn't parse, and awaiting the whole access changes null handling
        }

        if (semanticModel.GetEnclosingSymbol(blockingCall.SpanStart, context.CancellationToken) is not IMethodSymbol { IsAsync: true })
        {
            return;
        }

        context.RegisterCodeFix(
            CodeAction.Create(
                title: "Await instead of blocking",
                createChangedDocument: _ =>
                {
                    var awaitExpression = SyntaxFactory.ParseExpression($"await {taskExpression.WithoutTrivia()}");
                    if (NeedsParentheses(blockingCall))
                    {
                        awaitExpression = SyntaxFactory.ParenthesizedExpression(awaitExpression);
                    }

                    awaitExpression = awaitExpression.WithTriviaFrom(blockingCall);
                    return Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(blockingCall, awaitExpression)));
                },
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
    /// False where C# forbids await even inside an async function: a lock body (CS1996), a catch filter
    /// (CS7094), an unsafe context (CS4004: an unsafe block, or an unsafe member or type) and any query clause
    /// after the first from (CS1995).
    /// The lock, catch-filter and query checks stop at the nearest enclosing function, since a nested lambda
    /// starts a new await context. The unsafe check doesn't (see <see cref="InUnsafeContext"/>).
    /// </summary>
    private static bool AwaitAllowedAt(SyntaxNode node)
    {
        if (InUnsafeContext(node))
        {
            return false;
        }

        var child = node;
        foreach (var ancestor in node.Ancestors())
        {
            switch (ancestor)
            {
                case AnonymousFunctionExpressionSyntax:
                case LocalFunctionStatementSyntax:
                case BaseMethodDeclarationSyntax:
                case AccessorDeclarationSyntax:
                    return true;
                case LockStatementSyntax @lock when @lock.Statement == child:
                case CatchFilterClauseSyntax:
                    return false;
                case QueryExpressionSyntax query when query.FromClause.Expression != child && child != query.FromClause:
                    return false;
                case QueryExpressionSyntax:
                    break;
            }

            child = ancestor;
        }

        return true;
    }

    /// <summary>
    /// An unsafe context is lexical: an unsafe block, or a local function, member or type marked unsafe,
    /// covers everything inside it, including nested lambdas and local functions.
    /// </summary>
    private static bool InUnsafeContext(SyntaxNode node) =>
        node.Ancestors().Any(ancestor => ancestor switch
        {
            UnsafeStatementSyntax => true,
            LocalFunctionStatementSyntax localFunction => localFunction.Modifiers.Any(SyntaxKind.UnsafeKeyword),
            MemberDeclarationSyntax member => member.Modifiers.Any(SyntaxKind.UnsafeKeyword),
            _ => false,
        });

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

    private static bool TryGetBlockingCall(SyntaxNode node, out ExpressionSyntax blockingCall, out ExpressionSyntax taskExpression)
    {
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
                return true;

            default:
                blockingCall = null!;
                taskExpression = null!;
                return false;
        }
    }
}
