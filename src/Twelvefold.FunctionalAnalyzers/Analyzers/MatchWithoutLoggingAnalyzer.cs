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
    private const string LoggingNamespace = "Microsoft.Extensions.Logging";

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

            // A lambda, or an anonymous method: "delegate (Error e) { return Left(e); }".
            if (expression is not AnonymousFunctionExpressionSyntax function)
            {
                continue;
            }

            if (TryGetLeftWithoutLogging(function, argument, context, out var offendingExpression))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    DiagnosticDescriptors.MatchWithoutLogging,
                    offendingExpression?.GetLocation() ?? function.GetLocation()));
            }
        }
    }

    private static bool TryGetLeftWithoutLogging(
        AnonymousFunctionExpressionSyntax function,
        ArgumentSyntax argument,
        SyntaxNodeAnalysisContext context,
        out ExpressionSyntax? offendingExpression)
    {
        offendingExpression = null;

        var returnExpressions = GetReturnExpressions(function).SelectMany(ReturnedValues).ToList();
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

        if (HasLogging(function, semanticModel, cancellationToken) || IsAcknowledged(function, argument))
        {
            return false;
        }

        offendingExpression = leftExpressions[0];
        return true;
    }

    private static IEnumerable<ExpressionSyntax> GetReturnExpressions(AnonymousFunctionExpressionSyntax function)
    {
        switch (function.Body)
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
    /// The values an expression can return, looking through parentheses, casts, the null-forgiving <c>!</c>, the
    /// branches of <c>?:</c> and <c>switch</c> expressions and both sides of <c>??</c>: in
    /// <c>c ? Left(e) : Right(0)</c>, both calls.
    /// </summary>
    private static IEnumerable<ExpressionSyntax> ReturnedValues(ExpressionSyntax expression) =>
        expression switch
        {
            ParenthesizedExpressionSyntax parenthesized => ReturnedValues(parenthesized.Expression),
            CastExpressionSyntax cast => ReturnedValues(cast.Expression),
            PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression) =>
                ReturnedValues(postfix.Operand),
            BinaryExpressionSyntax coalesce when coalesce.IsKind(SyntaxKind.CoalesceExpression) =>
                ReturnedValues(coalesce.Left).Concat(ReturnedValues(coalesce.Right)),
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

    private static bool HasLogging(AnonymousFunctionExpressionSyntax function, SemanticModel semanticModel, CancellationToken cancellationToken) =>
        function.Body
            .DescendantNodesAndSelf()
            .OfType<InvocationExpressionSyntax>()
            .Select(invocation => semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol as IMethodSymbol)
            .Any(methodSymbol => methodSymbol is not null && IsLoggingMethod(methodSymbol));

    /// <summary>
    /// True when a <c>// TFP002</c> comment belongs to the argument: inside the function, or on the lines above the
    /// argument (also above a <c>Left:</c> name). A comment at the end of a line, behind a comma or the opening
    /// parenthesis, belongs to neither neighbor. Counting it for the argument after it would silence a handler
    /// the comment's author wasn't looking at, and a way to suppress can be added later but not taken away.
    /// </summary>
    private static bool IsAcknowledged(AnonymousFunctionExpressionSyntax function, ArgumentSyntax argument) =>
        argument.GetLeadingTrivia()
            .Concat(function.DescendantTrivia())
            .Any(trivia => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
                && trivia.ToString().Contains("TFP002", StringComparison.Ordinal));

    /// <summary>
    /// A <c>Log…</c> method of Microsoft.Extensions.Logging, or a method the logging source generator implements:
    /// one marked <c>[LoggerMessage]</c>, whatever it is called and wherever it is declared.
    /// </summary>
    internal static bool IsLoggingMethod(IMethodSymbol methodSymbol)
    {
        // "logger.OrderFailed(e)" binds to the reduced form of an extension method; the attribute is on the declaration.
        var declared = methodSymbol.ReducedFrom ?? methodSymbol;
        if ((declared.PartialDefinitionPart ?? declared).GetAttributes().Any(IsLoggerMessageAttribute))
        {
            return true;
        }

        if (!methodSymbol.Name.StartsWith("Log", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var containingType = methodSymbol.ContainingType;
        if (containingType is null)
        {
            return false;
        }

        return FunctionalTypeInspector.IsNamespaceOrBelow(containingType.ContainingNamespace?.ToDisplayString(), LoggingNamespace);
    }

    private static bool IsLoggerMessageAttribute(AttributeData attribute) =>
        attribute.AttributeClass is { Name: "LoggerMessageAttribute" } attributeClass
        && attributeClass.ContainingNamespace?.ToDisplayString() == LoggingNamespace;
}
