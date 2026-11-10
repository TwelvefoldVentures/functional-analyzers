using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Twelvefold.FunctionalAnalyzers.Helpers;

namespace Twelvefold.FunctionalAnalyzers.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class BlockingTaskWaitAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DiagnosticDescriptors.BlockingTaskWait);

    public override void Initialize(AnalysisContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterSyntaxNodeAction(AnalyzeMemberAccess, SyntaxKind.SimpleMemberAccessExpression);
    }

    private static void AnalyzeMemberAccess(SyntaxNodeAnalysisContext context)
    {
        if (context.Node is not MemberAccessExpressionSyntax memberAccess)
        {
            return;
        }

        var semanticModel = context.SemanticModel;
        var cancellationToken = context.CancellationToken;
        var symbolInfo = semanticModel.GetSymbolInfo(memberAccess, cancellationToken);
        var symbol = symbolInfo.Symbol;

        if (symbol is IPropertySymbol { Name: "Result" } &&
            IsLanguageExtTaskLike(memberAccess.Expression, semanticModel, cancellationToken))
        {
            var location = GetDiagnosticLocation(memberAccess);
            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.BlockingTaskWait,
                location));
            return;
        }

        if (symbol is IPropertySymbol { Name: "Result" })
        {
            return;
        }

        if (symbol is IMethodSymbol methodSymbol &&
            string.Equals(methodSymbol.Name, "Wait", StringComparison.Ordinal) &&
            memberAccess.Parent is InvocationExpressionSyntax &&
            IsLanguageExtTaskLike(memberAccess.Expression, semanticModel, cancellationToken))
        {
            var location = GetDiagnosticLocation(memberAccess);
            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.BlockingTaskWait,
                location));
        }
    }

    private static Location GetDiagnosticLocation(MemberAccessExpressionSyntax memberAccess)
    {
        if (memberAccess.Parent is InvocationExpressionSyntax invocation)
        {
            if (invocation.Parent is ExpressionStatementSyntax statement)
            {
                return statement.GetLocation();
            }

            return invocation.GetLocation();
        }

        return memberAccess.GetLocation();
    }

    private static bool IsLanguageExtTaskLike(ExpressionSyntax expression, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        var typeInfo = semanticModel.GetTypeInfo(expression, cancellationToken);
        return IsTaskLikeType(typeInfo.Type) || IsTaskLikeType(typeInfo.ConvertedType);
    }

    private static bool IsTaskLikeType(ITypeSymbol? type)
    {
        if (type is null)
        {
            return false;
        }

        var display = type.ToDisplayString(FunctionalTypeInspector.FullyQualifiedFormat);
        if (display.StartsWith("global::System.Threading.Tasks.Task", StringComparison.Ordinal) ||
            display.StartsWith("global::System.Threading.Tasks.ValueTask", StringComparison.Ordinal))
        {
            return true;
        }

        if (display.StartsWith("global::LanguageExt", StringComparison.Ordinal))
        {
            return true;
        }

        if (type is INamedTypeSymbol named && named.IsGenericType)
        {
            return IsTaskLikeType(named.ConstructedFrom);
        }

        return false;
    }
}
