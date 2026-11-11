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
/// Rewrites <c>task.Result</c>, <c>task.Wait()</c> and <c>task.GetAwaiter().GetResult()</c> to <c>await task</c>.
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

        if (semanticModel.GetEnclosingSymbol(blockingCall.SpanStart, context.CancellationToken) is not IMethodSymbol { IsAsync: true })
        {
            return;
        }

        context.RegisterCodeFix(
            CodeAction.Create(
                title: "Await instead of blocking",
                createChangedDocument: _ =>
                {
                    var awaitExpression = SyntaxFactory.ParseExpression($"await {taskExpression.WithoutTrivia()}")
                        .WithTriviaFrom(blockingCall);
                    return Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(blockingCall, awaitExpression)));
                },
                equivalenceKey: nameof(BlockingTaskWaitCodeFixProvider)),
            context.Diagnostics);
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

            // task.Wait()
            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Wait" } wait } waitCall:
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
