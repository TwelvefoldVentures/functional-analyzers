using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;
using Twelvefold.FunctionalAnalyzers.Helpers;

namespace Twelvefold.FunctionalAnalyzers.CodeFixes;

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
        if (root is null)
        {
            return;
        }

        var spanNode = root.FindNode(context.Span, getInnermostNodeForTie: true);
        var memberAccess = spanNode
            .DescendantNodesAndSelf()
            .OfType<MemberAccessExpressionSyntax>()
            .FirstOrDefault();
        if (memberAccess is null)
        {
            return;
        }

        context.RegisterCodeFix(
            CodeAction.Create(
                title: "Await asynchronously",
                createChangedDocument: cancellationToken => ReplaceWithAwaitAsync(context.Document, memberAccess, cancellationToken),
                equivalenceKey: nameof(BlockingTaskWaitCodeFixProvider)),
            context.Diagnostics);
    }

    private static async Task<Document> ReplaceWithAwaitAsync(Document document, MemberAccessExpressionSyntax memberAccess, CancellationToken cancellationToken)
    {
        var editor = await DocumentEditor.CreateAsync(document, cancellationToken).ConfigureAwait(false);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (semanticModel is null)
        {
            return document;
        }

        var awaitExpression = SyntaxFactory.AwaitExpression(memberAccess.Expression.WithoutTrivia())
            .WithTriviaFrom(memberAccess.Expression);

        if (memberAccess.Parent is InvocationExpressionSyntax invocation && memberAccess.Name.Identifier.Text == "Wait")
        {
            var awaited = awaitExpression.WithTriviaFrom(invocation);
            editor.ReplaceNode(invocation, awaited);
        }
        else
        {
            var awaited = awaitExpression.WithTriviaFrom(memberAccess);
            editor.ReplaceNode(memberAccess, awaited);
        }

        var enclosingSymbol = semanticModel.GetEnclosingSymbol(memberAccess.SpanStart, cancellationToken) as IMethodSymbol;
        if (enclosingSymbol is not null && !enclosingSymbol.IsAsync)
        {
            var statement = memberAccess.FirstAncestorOrSelf<StatementSyntax>();
            if (statement is not null)
            {
                var commentTrivia = SyntaxFactory.Comment("// TODO: mark method async and propagate LanguageExt pipeline instead of blocking (TFP003)");
                var updatedStatement = statement.WithLeadingTrivia(
                    statement.GetLeadingTrivia().Insert(0, SyntaxFactory.ElasticCarriageReturnLineFeed)
                        .Insert(0, commentTrivia));
                editor.ReplaceNode(statement, updatedStatement);
            }
        }

        return editor.GetChangedDocument();
    }
}
