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

        // ValueText: "@Verbatim_Name" is the method Verbatim_Name. The name is checked first: it is only text,
        // and most methods pass, so the semantic model is asked only about the few that don't.
        var methodName = methodDeclaration.Identifier.ValueText;
        if (methodName.IndexOf('_') < 0 || methodDeclaration.AttributeLists.Count == 0)
        {
            return;
        }

        // Only test methods (xUnit, NUnit, MSTest) are checked.
        if (!HasTestAttribute(context, methodDeclaration))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            DiagnosticDescriptors.TestMethodNaming,
            methodDeclaration.Identifier.GetLocation(),
            methodName));
    }

    private static bool HasTestAttribute(SyntaxNodeAnalysisContext context, MethodDeclarationSyntax methodDeclaration)
    {
        var methodSymbol = context.SemanticModel.GetDeclaredSymbol(methodDeclaration, context.CancellationToken);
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

            // xUnit, NUnit and MSTest test attributes, matched by namespace and name so a generic one
            // (NUnit's TestCase<T>) matches too, and through base types so a derived one ([SkippableFact]) does.
            for (var type = attributeClass; type is not null; type = type.BaseType)
            {
                if (TestAttributeNames.Contains(type.ContainingNamespace?.ToDisplayString() + "." + type.Name))
                {
                    return true;
                }
            }

            return false;
        });
    }

    private static readonly System.Collections.Generic.HashSet<string> TestAttributeNames = new()
    {
        "Xunit.FactAttribute",
        "Xunit.TheoryAttribute",
        "NUnit.Framework.TestAttribute",
        "NUnit.Framework.TestCaseAttribute",
        "NUnit.Framework.TestCaseSourceAttribute",
        "NUnit.Framework.TheoryAttribute",
        "Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute",
        "Microsoft.VisualStudio.TestTools.UnitTesting.DataTestMethodAttribute",
    };
}
