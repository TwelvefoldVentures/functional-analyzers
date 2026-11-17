using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Twelvefold.FunctionalAnalyzers.Helpers;

namespace Twelvefold.FunctionalAnalyzers.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ThrowInFunctionalReturnAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DiagnosticDescriptors.ThrowInFunctionalReturn);

    public override void Initialize(AnalysisContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterSyntaxNodeAction(AnalyzeThrow, SyntaxKind.ThrowStatement, SyntaxKind.ThrowExpression);
    }

    private static void AnalyzeThrow(SyntaxNodeAnalysisContext context)
    {
        // The nearest enclosing method, local function or lambda decides, so a throw inside a lambda
        // that returns a plain value (for example one passed to Try or Eff) is left alone.
        var returnType = FunctionalTypeInspector.GetEnclosingReturnType(
            context.SemanticModel, context.Node.SpanStart, context.CancellationToken);

        if (!FunctionalTypeInspector.ReturnsFunctionalType(returnType))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.ThrowInFunctionalReturn,
            context.Node.GetLocation(),
            FunctionKind(context.SemanticModel.GetEnclosingSymbol(context.Node.SpanStart, context.CancellationToken))));
    }

    /// <summary>What the message calls the function that decides, with its article: "a method", "an operator".</summary>
    private static string FunctionKind(ISymbol? symbol) =>
        symbol switch
        {
            IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } function => IsAnonymousMethod(function) ? "an anonymous method" : "a lambda",
            IMethodSymbol { MethodKind: MethodKind.LocalFunction } => "a local function",
            IMethodSymbol { MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet, AssociatedSymbol: IPropertySymbol { IsIndexer: true } } => "an indexer",
            IMethodSymbol { MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet } => "a property",
            IPropertySymbol { IsIndexer: true } => "an indexer",
            IPropertySymbol => "a property",
            IMethodSymbol { MethodKind: MethodKind.Conversion or MethodKind.UserDefinedOperator } => "an operator",
            // "static T IOps<C>.operator +(…)": its kind is the explicit implementation, the operator is what it implements.
            IMethodSymbol { MethodKind: MethodKind.ExplicitInterfaceImplementation } method
                when method.ExplicitInterfaceImplementations.Any(implemented => implemented.MethodKind is MethodKind.Conversion or MethodKind.UserDefinedOperator) => "an operator",
            _ => "a method",
        };

    /// <summary><c>delegate (int x) { … }</c> rather than <c>x => …</c>.</summary>
    private static bool IsAnonymousMethod(IMethodSymbol function) =>
        function.DeclaringSyntaxReferences.Any(reference => reference.GetSyntax() is AnonymousMethodExpressionSyntax);
}
