using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Twelvefold.FunctionalAnalyzers.Helpers;

namespace Twelvefold.FunctionalAnalyzers.CodeFixes;

/// <summary>
/// Adds <c>logger.LogWarning("Returning Left: {Left}", left);</c> before the Left is returned, using an
/// <c>ILogger</c> local, parameter, field or property that is in scope and that the lambda can use (the edit
/// must compile; see <see cref="CompileCheck"/>). With no such logger there is no fix: adding the "// TFP002"
/// acknowledgment comment would only silence the rule.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(MatchWithoutLoggingCodeFixProvider))]
[Shared]
public sealed class MatchWithoutLoggingCodeFixProvider : CodeFixProvider
{
    private const string LoggingNamespace = "Microsoft.Extensions.Logging";

    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(RuleIdentifiers.MatchWithoutLogging);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var semanticModel = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || semanticModel is null)
        {
            return;
        }

        var leftExpression = root.FindNode(context.Span, getInnermostNodeForTie: true) as ExpressionSyntax;
        var lambda = leftExpression?.FirstAncestorOrSelf<LambdaExpressionSyntax>();
        if (leftExpression is null || lambda is null)
        {
            return;
        }

        // Try each logger in scope, nearest first, and offer the first one whose edit compiles. What a lambda can
        // capture depends on static contexts, structs, initializers, ref kinds and declaration order, so the
        // compiler decides rather than a copy of those rules.
        var compileCheck = CompileCheck.For(context.Document);
        foreach (var logger in FindLoggers(semanticModel, lambda))
        {
            var changed = AddLogging(context.Document, root, semanticModel, lambda, leftExpression, logger);
            if (await compileCheck.AddsErrorsAsync(changed, context.CancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            context.RegisterCodeFix(
                CodeAction.Create(
                    title: $"Log with '{logger.Name}' before returning Left",
                    createChangedDocument: cancellationToken => CodeFixCleanup.FormatAsync(changed, cancellationToken),
                    equivalenceKey: nameof(MatchWithoutLoggingCodeFixProvider)),
                context.Diagnostics);
            return;
        }
    }

    private static Document AddLogging(
        Document document,
        SyntaxNode root,
        SemanticModel semanticModel,
        LambdaExpressionSyntax lambda,
        ExpressionSyntax leftExpression,
        ISymbol logger)
    {
        var parameterName = lambda switch
        {
            SimpleLambdaExpressionSyntax simple => simple.Parameter.Identifier.ValueText,
            ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 1 } parenthesized =>
                parenthesized.ParameterList.Parameters[0].Identifier.ValueText,
            _ => null,
        };

        var logCall = parameterName is null
            ? $"{logger.Name}.LogWarning(\"Returning Left\");"
            : $"{logger.Name}.LogWarning(\"Returning Left: {{Left}}\", {parameterName});";
        var logStatement = SyntaxFactory.ParseStatement(logCall).WithAdditionalAnnotations(Formatter.Annotation);

        SyntaxNode newRoot;
        if (lambda.Body is ExpressionSyntax body)
        {
            var block = SyntaxFactory.Block(
                    logStatement,
                    SyntaxFactory.ReturnStatement(body.WithoutTrivia()))
                .WithAdditionalAnnotations(Formatter.Annotation);
            var newLambda = lambda
                .WithExpressionBody(null)
                .WithBlock(block)
                .WithArrowToken(lambda.ArrowToken.WithTrailingTrivia(SyntaxFactory.ElasticCarriageReturnLineFeed))
                .WithAdditionalAnnotations(Formatter.Annotation);
            newRoot = root.ReplaceNode(lambda, newLambda);
        }
        else
        {
            var statement = leftExpression.FirstAncestorOrSelf<StatementSyntax>();
            if (statement is null)
            {
                return document;
            }

            newRoot = root.InsertNodesBefore(statement, new[]
            {
                logStatement
                    .WithLeadingTrivia(statement.GetLeadingTrivia())
                    .WithTrailingTrivia(statement.GetTrailingTrivia()),
            });
        }

        if (!LoggingExtensionsInScope(semanticModel, lambda.SpanStart, logger) && newRoot is CompilationUnitSyntax unit)
        {
            newRoot = unit.AddUsings(SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(LoggingNamespace)))
                .WithAdditionalAnnotations(Formatter.Annotation);
        }

        return document.WithSyntaxRoot(newRoot);
    }

    /// <summary>
    /// The ILogger locals, parameters, fields and properties in scope at the lambda, in the order the fix prefers
    /// them: locals and parameters, then fields, then properties.
    /// </summary>
    private static IEnumerable<ISymbol> FindLoggers(SemanticModel semanticModel, LambdaExpressionSyntax lambda) =>
        semanticModel.LookupSymbols(lambda.SpanStart)
            .Select(symbol => symbol switch
            {
                ILocalSymbol local => (symbol, type: local.Type, rank: 0),
                IParameterSymbol parameter => (symbol, type: parameter.Type, rank: 0),
                IFieldSymbol field => (symbol, type: field.Type, rank: 1),
                IPropertySymbol property => (symbol, type: property.Type, rank: 2),
                _ => (symbol, type: (ITypeSymbol?)null, rank: int.MaxValue),
            })
            .Where(candidate => candidate.type is not null && IsLogger(candidate.type))
            .OrderBy(candidate => candidate.rank)
            .Select(candidate => candidate.symbol);

    private static bool IsLogger(ITypeSymbol type) =>
        IsLoggerInterface(type) || type.AllInterfaces.Any(IsLoggerInterface);

    private static bool IsLoggerInterface(ITypeSymbol type) =>
        type is INamedTypeSymbol { Name: "ILogger" } named
        && named.ContainingNamespace?.ToDisplayString() == LoggingNamespace;

    private static bool LoggingExtensionsInScope(SemanticModel semanticModel, int position, ISymbol logger)
    {
        var loggerType = logger switch
        {
            ILocalSymbol local => local.Type,
            IParameterSymbol parameter => parameter.Type,
            IFieldSymbol field => field.Type,
            IPropertySymbol property => property.Type,
            _ => null,
        };

        return loggerType is not null
            && !semanticModel.LookupSymbols(position, loggerType, "LogWarning", includeReducedExtensionMethods: true).IsEmpty;
    }
}
