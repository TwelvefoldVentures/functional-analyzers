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
            // Left: (e => …) and Left: (Func<…>)(e => …) pass a lambda too.
            var expression = argument.Expression;
            while (expression is ParenthesizedExpressionSyntax or CastExpressionSyntax)
            {
                expression = expression is ParenthesizedExpressionSyntax parenthesized
                    ? parenthesized.Expression
                    : ((CastExpressionSyntax)expression).Expression;
            }

            if (expression is not LambdaExpressionSyntax lambda)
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

        var returnExpressions = GetReturnExpressions(lambda).SelectMany(ReturnedValues).ToList();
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

    /// <summary>
    /// The values an expression can return, looking through parentheses, casts and the branches of <c>?:</c> and
    /// <c>switch</c> expressions: in <c>c ? Left(e) : Right(0)</c>, both calls.
    /// </summary>
    private static IEnumerable<ExpressionSyntax> ReturnedValues(ExpressionSyntax expression) =>
        expression switch
        {
            ParenthesizedExpressionSyntax parenthesized => ReturnedValues(parenthesized.Expression),
            CastExpressionSyntax cast => ReturnedValues(cast.Expression),
            ConditionalExpressionSyntax conditional => ReturnedValues(conditional.WhenTrue).Concat(ReturnedValues(conditional.WhenFalse)),
            SwitchExpressionSyntax switchExpression => switchExpression.Arms.SelectMany(arm => ReturnedValues(arm.Expression)),
            _ => new[] { expression },
        };

    /// <summary>
    /// A LanguageExt Left: a call to a method named Left declared in LanguageExt or a namespace below it
    /// (<c>Prelude.Left</c>, v4's <c>Either&lt;L, R&gt;.Left</c>, v5's <c>Either.Left</c>), or v5's
    /// <c>new Either&lt;L, R&gt;.Left(…)</c>, a nested type.
    /// </summary>
    private static bool IsLeftExpression(ExpressionSyntax expression, SemanticModel semanticModel, CancellationToken cancellationToken) =>
        expression switch
        {
            InvocationExpressionSyntax invocation =>
                semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol { Name: "Left" } method
                && FunctionalTypeInspector.IsInLanguageExtNamespaceOrBelow(method),
            ObjectCreationExpressionSyntax creation =>
                semanticModel.GetTypeInfo(creation, cancellationToken).Type is INamedTypeSymbol { Name: "Left" } type
                && FunctionalTypeInspector.IsInLanguageExtNamespaceOrBelow(type),
            _ => false,
        };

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

        return FunctionalTypeInspector.IsNamespaceOrBelow(containingType.ContainingNamespace?.ToDisplayString(), "Microsoft.Extensions.Logging");
    }
}
