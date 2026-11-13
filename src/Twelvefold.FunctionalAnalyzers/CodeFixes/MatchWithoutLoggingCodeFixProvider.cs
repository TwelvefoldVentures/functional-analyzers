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
/// <c>ILogger</c> local, parameter, field or property that is in scope. With no logger in scope there is
/// no fix: adding the "// TFP002" acknowledgment comment would only silence the rule.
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

        var logger = FindLogger(semanticModel, lambda);
        if (logger is null)
        {
            return;
        }

        context.RegisterCodeFix(
            CodeAction.Create(
                title: $"Log with '{logger.Name}' before returning Left",
                createChangedDocument: cancellationToken => CodeFixCleanup.FormatAsync(
                    AddLogging(context.Document, root, semanticModel, lambda, leftExpression, logger), cancellationToken),
                equivalenceKey: nameof(MatchWithoutLoggingCodeFixProvider)),
            context.Diagnostics);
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
    /// Finds an ILogger usable from the lambda: locals and parameters first, then fields and properties.
    /// Instance members are skipped when the code is in a static context. Inside a static lambda or static
    /// local function, locals and parameters declared outside it can't be captured, so they are skipped too.
    /// </summary>
    private static ISymbol? FindLogger(SemanticModel semanticModel, LambdaExpressionSyntax lambda)
    {
        var position = lambda.SpanStart;
        var staticBoundary = lambda.AncestorsAndSelf().FirstOrDefault(IsStaticFunction);
        var enclosingSymbol = semanticModel.GetEnclosingSymbol(position);
        var isStaticContext = staticBoundary is not null || IsStaticContext(enclosingSymbol);
        var inStruct = enclosingSymbol?.ContainingType?.IsValueType ?? false;

        // A field or property initializer can't use instance members (CS0236), though primary constructor
        // parameters are allowed there, so this only applies to fields and properties.
        var inInitializer = OutermostMember(enclosingSymbol) is IFieldSymbol or IPropertySymbol;

        ISymbol? best = null;
        var bestRank = int.MaxValue;
        foreach (var symbol in semanticModel.LookupSymbols(position))
        {
            var (type, rank) = symbol switch
            {
                ILocalSymbol local => (local.Type, 0),
                IParameterSymbol parameter => (parameter.Type, 0),
                IFieldSymbol field => (field.Type, 1),
                IPropertySymbol property => (property.Type, 2),
                _ => (null, int.MaxValue),
            };

            if (type is null || !IsLogger(type) || (isStaticContext && rank > 0 && !symbol.IsStatic))
            {
                continue;
            }

            if (rank == 0 && staticBoundary is not null && !IsDeclaredWithin(symbol, staticBoundary))
            {
                continue;
            }

            // A primary constructor parameter is in scope across the type body, but a static member can't use it.
            if (isStaticContext && symbol is IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Constructor } })
            {
                continue;
            }

            if (inInitializer && rank > 0 && !symbol.IsStatic)
            {
                continue;
            }

            // A lambda can't capture an in, ref or out parameter, or a ref local (CS1628, CS8175).
            if (symbol is IParameterSymbol { RefKind: not RefKind.None } or ILocalSymbol { RefKind: not RefKind.None })
            {
                continue;
            }

            // Lookup returns every local in the block, including ones declared after (or around) the lambda (CS0841).
            if (symbol is ILocalSymbol && !IsDeclaredBefore(symbol, lambda))
            {
                continue;
            }

            // A lambda in a struct can't reach instance members (CS1673) or primary constructor parameters (CS9111).
            if (inStruct && (rank > 0 ? !symbol.IsStatic
                    : symbol is IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Constructor } }))
            {
                continue;
            }

            if (rank < bestRank)
            {
                best = symbol;
                bestRank = rank;
            }
        }

        return best;
    }

    private static bool IsStaticFunction(SyntaxNode node) => node switch
    {
        AnonymousFunctionExpressionSyntax function => function.Modifiers.Any(SyntaxKind.StaticKeyword),
        LocalFunctionStatementSyntax function => function.Modifiers.Any(SyntaxKind.StaticKeyword),
        _ => false,
    };

    private static bool IsDeclaredBefore(ISymbol symbol, SyntaxNode node) =>
        symbol.DeclaringSyntaxReferences.Any(reference =>
            reference.SyntaxTree == node.SyntaxTree && reference.Span.End <= node.SpanStart);

    private static bool IsDeclaredWithin(ISymbol symbol, SyntaxNode boundary) =>
        symbol.DeclaringSyntaxReferences.Any(reference =>
            reference.SyntaxTree == boundary.SyntaxTree && boundary.Span.Contains(reference.Span));

    /// <summary>The member a position belongs to, walking out of lambdas and local functions.</summary>
    private static ISymbol? OutermostMember(ISymbol? symbol)
    {
        while (symbol is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction } nested)
        {
            symbol = nested.ContainingSymbol;
        }

        return symbol;
    }

    private static bool IsStaticContext(ISymbol? symbol)
    {
        // Walk out of lambdas and local functions to the declaring member.
        while (symbol is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction } nested)
        {
            if (nested.IsStatic && nested.MethodKind == MethodKind.LocalFunction)
            {
                return true;
            }

            symbol = nested.ContainingSymbol;
        }

        return symbol?.IsStatic ?? false;
    }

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
