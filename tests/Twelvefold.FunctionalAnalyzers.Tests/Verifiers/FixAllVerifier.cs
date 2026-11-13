using System.Collections.Immutable;
using LanguageExt;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.Extensions.Logging;
using Roslynator.Testing.CSharp;
using Xunit;

namespace Twelvefold.FunctionalAnalyzers.Tests.Verifiers;

/// <summary>
/// Runs Fix All the way an IDE does: pick one offered action by title, then apply the provider's Fix All
/// provider over the document with that action's equivalence key. Roslynator.Testing has no Fix All support.
/// </summary>
internal static class FixAllVerifier<TAnalyzer, TCodeFix>
    where TAnalyzer : DiagnosticAnalyzer, new()
    where TCodeFix : CodeFixProvider, new()
{
    public static async Task VerifyFixAllAsync(string source, string actionTitle, string expected)
    {
        var analyzer = new TAnalyzer();
        var provider = new TCodeFix();

        using var workspace = new AdhocWorkspace();
        var references = CSharpTestOptions.Default.MetadataReferences.Concat(new[]
        {
            MetadataReference.CreateFromFile(typeof(Option<>).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(ILogger).Assembly.Location),
        });
        var project = workspace.AddProject("Test", LanguageNames.CSharp)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .WithParseOptions(new CSharpParseOptions(LanguageVersion.Preview))
            .WithMetadataReferences(references);
        var document = project.AddDocument("Test.cs", source);

        var diagnostics = await GetDiagnosticsAsync(document, analyzer).ConfigureAwait(false);
        Assert.NotEmpty(diagnostics);

        CodeAction? chosen = null;
        foreach (var diagnostic in diagnostics)
        {
            var actions = new List<CodeAction>();
            var context = new CodeFixContext(document, diagnostic, (action, _) => actions.Add(action), CancellationToken.None);
            await provider.RegisterCodeFixesAsync(context).ConfigureAwait(false);
            chosen ??= actions.FirstOrDefault(action => action.Title == actionTitle);
        }

        Assert.NotNull(chosen);

        var fixAllContext = new FixAllContext(
            document,
            provider,
            FixAllScope.Document,
            chosen.EquivalenceKey,
            provider.FixableDiagnosticIds,
            new Provider(diagnostics),
            CancellationToken.None);
        var fixAll = await provider.GetFixAllProvider()!.GetFixAsync(fixAllContext).ConfigureAwait(false);
        Assert.NotNull(fixAll);

        var operations = await fixAll.GetOperationsAsync(CancellationToken.None).ConfigureAwait(false);
        var changed = operations.OfType<ApplyChangesOperation>().Single().ChangedSolution.GetDocument(document.Id)!;
        var text = await changed.GetTextAsync().ConfigureAwait(false);

        Assert.Equal(expected, text.ToString());
    }

    private static async Task<ImmutableArray<Diagnostic>> GetDiagnosticsAsync(Document document, DiagnosticAnalyzer analyzer)
    {
        var compilation = (await document.Project.GetCompilationAsync().ConfigureAwait(false))!;
        var options = new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty);
        return await compilation.WithAnalyzers(ImmutableArray.Create(analyzer), options)
            .GetAnalyzerDiagnosticsAsync().ConfigureAwait(false);
    }

    private sealed class Provider : FixAllContext.DiagnosticProvider
    {
        private readonly ImmutableArray<Diagnostic> _diagnostics;

        public Provider(ImmutableArray<Diagnostic> diagnostics) => _diagnostics = diagnostics;

        public override Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Diagnostic>>(_diagnostics);

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Diagnostic>>(Array.Empty<Diagnostic>());

        public override Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Diagnostic>>(_diagnostics);
    }
}
