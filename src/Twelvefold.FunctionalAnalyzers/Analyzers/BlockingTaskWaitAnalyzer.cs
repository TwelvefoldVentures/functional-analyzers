using System.Collections.Immutable;
using System.Threading;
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

        var location = GetBlockingCallLocation(memberAccess, context.SemanticModel, context.CancellationToken);
        if (location is not null)
        {
            context.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.BlockingTaskWait, location));
        }
    }

    /// <summary>
    /// Returns where to report when <paramref name="memberAccess"/> blocks on a Task or ValueTask whose result
    /// is a LanguageExt type: <c>.Result</c>, <c>.Wait()</c> or <c>.GetAwaiter().GetResult()</c>, including
    /// <c>.ConfigureAwait(…).GetAwaiter().GetResult()</c>.
    /// Plain tasks are left to general-purpose analyzers such as VSTHRD002.
    /// </summary>
    private static Location? GetBlockingCallLocation(
        MemberAccessExpressionSyntax memberAccess,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        switch (memberAccess.Name.Identifier.ValueText)
        {
            case "Result" when IsTaskOfLanguageExtType(memberAccess.Expression, semanticModel, cancellationToken)
                               && semanticModel.GetSymbolInfo(memberAccess, cancellationToken).Symbol is IPropertySymbol:
                return memberAccess.GetLocation();

            case "Wait" when memberAccess.Parent is InvocationExpressionSyntax invocation
                             && IsTaskOfLanguageExtType(memberAccess.Expression, semanticModel, cancellationToken):
                return invocation.Parent is ExpressionStatementSyntax statement
                    ? statement.GetLocation()
                    : invocation.GetLocation();

            case "GetResult" when memberAccess.Parent is InvocationExpressionSyntax getResult
                                  && memberAccess.Expression is InvocationExpressionSyntax
                                  {
                                      Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetAwaiter" } getAwaiter,
                                  }
                                  && (IsTaskOfLanguageExtType(getAwaiter.Expression, semanticModel, cancellationToken)
                                      || IsConfiguredTaskOfLanguageExtType(getAwaiter.Expression, semanticModel, cancellationToken)):
                return getResult.GetLocation();

            default:
                return null;
        }
    }

    private static bool IsTaskOfLanguageExtType(ExpressionSyntax expression, SemanticModel semanticModel, CancellationToken cancellationToken) =>
        FunctionalTypeInspector.TryUnwrapTaskLike(semanticModel.GetTypeInfo(expression, cancellationToken).Type, out _, out var resultType)
        && FunctionalTypeInspector.IsAnyLanguageExtType(resultType);

    /// <summary>
    /// True for <c>task.ConfigureAwait(…)</c> on a task of a LanguageExt type: a ConfiguredTaskAwaitable or
    /// ConfiguredValueTaskAwaitable whose result is a LanguageExt type.
    /// </summary>
    private static bool IsConfiguredTaskOfLanguageExtType(ExpressionSyntax expression, SemanticModel semanticModel, CancellationToken cancellationToken) =>
        semanticModel.GetTypeInfo(expression, cancellationToken).Type is INamedTypeSymbol
        {
            MetadataName: "ConfiguredTaskAwaitable`1" or "ConfiguredValueTaskAwaitable`1",
            ContainingNamespace: { Name: "CompilerServices", ContainingNamespace: { Name: "Runtime", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } },
        } configured
        && FunctionalTypeInspector.IsAnyLanguageExtType(configured.TypeArguments[0]);
}
