using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Twelvefold.FunctionalAnalyzers.Helpers;

namespace Twelvefold.FunctionalAnalyzers.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MatchWithoutLoggingAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DiagnosticDescriptors.MatchWithoutLogging);

    public override void Initialize(AnalysisContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterSyntaxNodeAction(AnalyzeMatchInvocation, SyntaxKind.InvocationExpression);
    }

    private static void AnalyzeMatchInvocation(SyntaxNodeAnalysisContext context)
    {
        if (context.Node is not InvocationExpressionSyntax invocation)
        {
            return;
        }

        var symbol = context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol as IMethodSymbol;
        if (symbol is null || !string.Equals(symbol.Name, "Match", StringComparison.Ordinal))
        {
            return;
        }

        var arguments = invocation.ArgumentList.Arguments;
        foreach (var argument in arguments)
        {
            if (argument.Expression is not LambdaExpressionSyntax lambda)
            {
                continue;
            }

            if (TryGetLeftWithoutLogging(lambda, context, out var offendingExpression))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    DiagnosticDescriptors.MatchWithoutLogging,
                    offendingExpression?.GetLocation() ?? lambda.GetLocation()));
            }
        }
    }

    private static bool TryGetLeftWithoutLogging(
        LambdaExpressionSyntax lambda,
        SyntaxNodeAnalysisContext context,
        out ExpressionSyntax? offendingExpression)
    {
        offendingExpression = null;

        var returnExpressions = GetReturnExpressions(lambda).ToList();
        if (returnExpressions.Count == 0)
        {
            return false;
        }

        var semanticModel = context.SemanticModel;
        var cancellationToken = context.CancellationToken;

        var leftExpressions = returnExpressions
            .Where(expr => IsLeftExpression(expr, semanticModel, cancellationToken))
            .ToList();

        if (leftExpressions.Count == 0)
        {
            return false;
        }

        if (HasLogging(lambda, semanticModel, cancellationToken))
        {
            return false;
        }

        offendingExpression = leftExpressions[0];
        return true;
    }

    private static IEnumerable<ExpressionSyntax> GetReturnExpressions(LambdaExpressionSyntax lambda)
    {
        switch (lambda.Body)
        {
            case ExpressionSyntax expression:
                yield return expression;
                break;
            case BlockSyntax block:
                foreach (var expression in block.Statements
                             .OfType<ReturnStatementSyntax>()
                             .Select(statement => statement.Expression)
                             .Where(expression => expression is not null))
                {
                    yield return expression!;
                }
                break;
        }
    }

    private static bool IsLeftExpression(ExpressionSyntax expression, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        if (expression is InvocationExpressionSyntax invocation)
        {
            var methodSymbol = semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol as IMethodSymbol;
            if (methodSymbol is null)
            {
                return false;
            }

            if (!string.Equals(methodSymbol.Name, "Left", StringComparison.Ordinal))
            {
                return false;
            }

            var containingNamespace = methodSymbol.ContainingNamespace?.ToDisplayString();
            return containingNamespace is not null && containingNamespace.StartsWith("LanguageExt", StringComparison.Ordinal);
        }

        return false;
    }

    private static bool HasLogging(LambdaExpressionSyntax lambda, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        var hasLoggingInvocation = lambda.Body
            .DescendantNodesAndSelf()
            .OfType<InvocationExpressionSyntax>()
            .Select(invocation => semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol as IMethodSymbol)
            .Any(methodSymbol => methodSymbol is not null && IsLoggingMethod(methodSymbol));

        if (hasLoggingInvocation)
        {
            return true;
        }

        return lambda.DescendantTrivia()
            .Any(trivia => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) &&
                            trivia.ToString().Contains("TFP002", StringComparison.Ordinal));
    }

    private static bool IsLoggingMethod(IMethodSymbol methodSymbol)
    {
        if (!methodSymbol.Name.StartsWith("Log", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var containingType = methodSymbol.ContainingType;
        if (containingType is null)
        {
            return false;
        }

        var namespaceName = containingType.ContainingNamespace?.ToDisplayString();
        return namespaceName is not null && namespaceName.StartsWith("Microsoft.Extensions.Logging", StringComparison.Ordinal);
    }
}
