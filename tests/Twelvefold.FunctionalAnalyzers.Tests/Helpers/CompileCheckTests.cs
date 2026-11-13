using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Twelvefold.FunctionalAnalyzers.Helpers;
using Xunit;

namespace Twelvefold.FunctionalAnalyzers.Tests.Helpers;

[SuppressMessage("Usage", "CA1515:Consider making public types internal", Justification = "xUnit requires public test classes for discovery.")]
[Trait("Category", "Unit")]
public class CompileCheckTests
{
    // BS-RS-003: an edit can put a token into the tree whose text doesn't parse as that token (Renamer does this
    // with "404Name"). The semantic model of the edited tree doesn't see it; the reparsed text does.
    [Fact]
    public async Task SeesSyntaxErrorsThatOnlyAppearWhenTheTextIsReparsed()
    {
        using var workspace = new AdhocWorkspace();
        var document = workspace.AddProject("Test", LanguageNames.CSharp)
            .WithMetadataReferences(new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) })
            .AddDocument("Test.cs", "public class C { public void M() { } }");

        var root = (await document.GetSyntaxRootAsync(TestContext.Current.CancellationToken))!;
        var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
        var changed = document.WithSyntaxRoot(root.ReplaceToken(method.Identifier, SyntaxFactory.Identifier("404M")));

        Assert.True(await CompileCheck.AddsErrorsAsync(document, changed, TestContext.Current.CancellationToken));
    }

    // BS-RS-001 case B: a copied #endif is structured trivia in the edited tree and only fails when reparsed (CS1028).
    [Fact]
    public async Task SeesStrayDirectiveCopiedAsTrivia()
    {
        using var workspace = new AdhocWorkspace();
        var document = workspace.AddProject("Test", LanguageNames.CSharp)
            .WithMetadataReferences(new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) })
            .AddDocument("Test.cs", "#define A\npublic class C\n{\n    public int M()\n    {\n#if A\n        var x = 1;\n#endif\n        return 0;\n    }\n}\n");

        var root = (await document.GetSyntaxRootAsync(TestContext.Current.CancellationToken))!;
        var statement = root.DescendantNodes().OfType<ReturnStatementSyntax>().Single();
        var copy = SyntaxFactory.ParseStatement("M();").WithLeadingTrivia(statement.GetLeadingTrivia()).WithTrailingTrivia(SyntaxFactory.LineFeed);
        var changed = document.WithSyntaxRoot(root.InsertNodesBefore(statement, new[] { copy }));

        Assert.True(await CompileCheck.AddsErrorsAsync(document, changed, TestContext.Current.CancellationToken));
    }

    // PR #9 review: a warning raised to an error in .editorconfig is an error for the check too. The reparsed tree
    // must not lose the per-file severities, which the compilation keys by tree.
    [Fact]
    public async Task CountsWarningsRaisedToErrorsByEditorConfig()
    {
        using var workspace = new AdhocWorkspace();
        var project = workspace.AddProject("Test", LanguageNames.CSharp)
            .WithMetadataReferences(new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) });
        project = project.AddAnalyzerConfigDocument(
            ".editorconfig",
            Microsoft.CodeAnalysis.Text.SourceText.From("root = true\n[*.cs]\ndotnet_diagnostic.CS0168.severity = error\n"),
            filePath: "/src/.editorconfig").Project;
        var document = project.AddDocument("Test.cs", "public class C { public void M() { } }", filePath: "/src/Test.cs");

        var root = (await document.GetSyntaxRootAsync(TestContext.Current.CancellationToken))!;
        var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
        var changed = document.WithSyntaxRoot(root.ReplaceNode(
            method.Body!,
            SyntaxFactory.Block(SyntaxFactory.ParseStatement("int unused;"))));

        Assert.True(await CompileCheck.AddsErrorsAsync(document, changed, TestContext.Current.CancellationToken));
    }
}
