using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Twelvefold.FunctionalAnalyzers.Helpers;

namespace Twelvefold.FunctionalAnalyzers.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TestMethodNamingAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DiagnosticDescriptors.TestMethodNaming);

    public override void Initialize(AnalysisContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterSyntaxNodeAction(AnalyzeMethodDeclaration, SyntaxKind.MethodDeclaration);
    }

    private static void AnalyzeMethodDeclaration(SyntaxNodeAnalysisContext context)
    {
        if (context.Node is not MethodDeclarationSyntax methodDeclaration)
        {
            return;
        }

        // Check if method has [Fact] or [Theory] attribute using semantic analysis
        if (!HasTestAttribute(context, methodDeclaration))
        {
            return;
        }

        var methodName = methodDeclaration.Identifier.Text;

        // Check if name contains underscores
        if (ContainsUnderscores(methodName))
        {
            var diagnostic = Diagnostic.Create(
                DiagnosticDescriptors.TestMethodNaming,
                methodDeclaration.Identifier.GetLocation(),
                methodName);

            context.ReportDiagnostic(diagnostic);
        }
    }

    private static bool HasTestAttribute(SyntaxNodeAnalysisContext context, MethodDeclarationSyntax methodDeclaration)
    {
        var methodSymbol = context.SemanticModel.GetDeclaredSymbol(methodDeclaration);
        if (methodSymbol is null)
        {
            return false;
        }

        return methodSymbol.GetAttributes().Any(attr =>
        {
            var attributeClass = attr.AttributeClass;
            if (attributeClass is null)
            {
                return false;
            }

            // Check for xUnit.Fact or xUnit.Theory attributes by fully qualified name
            var fullName = attributeClass.ToDisplayString();
            return fullName == "Xunit.FactAttribute" || fullName == "Xunit.TheoryAttribute";
        });
    }

    private static bool ContainsUnderscores(string methodName)
    {
        return methodName.Contains('_');
    }

}
