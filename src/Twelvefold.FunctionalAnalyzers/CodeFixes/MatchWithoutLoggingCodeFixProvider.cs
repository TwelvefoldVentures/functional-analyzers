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

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(MatchWithoutLoggingCodeFixProvider))]
[Shared]
public sealed class MatchWithoutLoggingCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(RuleIdentifiers.MatchWithoutLogging);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null)
        {
            return;
        }

        var leftInvocation = root.FindNode(context.Span).FirstAncestorOrSelf<InvocationExpressionSyntax>();
        if (leftInvocation is null)
        {
            return;
        }

        var lambda = leftInvocation.FirstAncestorOrSelf<LambdaExpressionSyntax>();
        if (lambda is null)
        {
            return;
        }

        var semanticModel = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (semanticModel is null)
        {
            return;
        }

        var memberSymbol = semanticModel.GetEnclosingSymbol(lambda.SpanStart, context.CancellationToken);
        var memberName = memberSymbol?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) ?? "UnknownMember";

        context.RegisterCodeFix(
            CodeAction.Create(
                title: "Add logging before returning Left",
                createChangedDocument: cancellationToken => ReplaceWithGuardrailAsync(context.Document, leftInvocation, memberName, cancellationToken),
                equivalenceKey: nameof(MatchWithoutLoggingCodeFixProvider)),
            context.Diagnostics);
    }

    private static async Task<Document> ReplaceWithGuardrailAsync(
        Document document,
        InvocationExpressionSyntax leftInvocation,
        string memberName,
        CancellationToken cancellationToken)
    {
        var editor = await DocumentEditor.CreateAsync(document, cancellationToken).ConfigureAwait(false);

        if (!TryCreateReplacementInvocation(leftInvocation, memberName, out var replacement))
        {
            return document;
        }

        editor.ReplaceNode(leftInvocation, replacement.WithTriviaFrom(leftInvocation));

        return editor.GetChangedDocument();
    }

    private static bool TryCreateReplacementInvocation(
        InvocationExpressionSyntax leftInvocation,
        string memberName,
        out InvocationExpressionSyntax replacement)
    {
        if (TryExtractTypeArguments(leftInvocation.Expression, out var leftType, out var rightType))
        {
            var payloadArgument = leftInvocation.ArgumentList.Arguments.FirstOrDefault();
            if (payloadArgument is not { Expression: { } payloadExpression })
            {
                replacement = leftInvocation;
                return false;
            }

            replacement = SyntaxFactory.InvocationExpression(
                SyntaxFactory.ParseExpression($"global::Twelvefold.Core.Functional.FunctionalGuardrails.LogLeft<{leftType}, {rightType}>"),
                SyntaxFactory.ArgumentList(
                    SyntaxFactory.SeparatedList(new[]
                    {
                        SyntaxFactory.Argument(payloadExpression),
                        SyntaxFactory.Argument(
                            SyntaxFactory.LiteralExpression(
                                SyntaxKind.StringLiteralExpression,
                                SyntaxFactory.Literal(memberName)))
                    })));
            return true;
        }

        replacement = leftInvocation;
        return false;
    }

    private static bool TryExtractTypeArguments(ExpressionSyntax expression, out string leftType, out string rightType)
    {
        if (expression is MemberAccessExpressionSyntax memberAccess && memberAccess.Name is GenericNameSyntax genericFromMember)
        {
            return TryExtractFromGeneric(genericFromMember, out leftType, out rightType);
        }

        if (expression is GenericNameSyntax genericName)
        {
            return TryExtractFromGeneric(genericName, out leftType, out rightType);
        }

        leftType = string.Empty;
        rightType = string.Empty;
        return false;
    }

    private static bool TryExtractFromGeneric(GenericNameSyntax genericName, out string leftType, out string rightType)
    {
        if (genericName.TypeArgumentList.Arguments.Count == 2)
        {
            leftType = genericName.TypeArgumentList.Arguments[0].ToString();
            rightType = genericName.TypeArgumentList.Arguments[1].ToString();
            return true;
        }

        leftType = string.Empty;
        rightType = string.Empty;
        return false;
    }
}
