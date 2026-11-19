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
        var provider = new TCodeFix();
        using var workspace = new AdhocWorkspace();
        var document = AddDocument(workspace, source);
        var diagnostics = await GetDiagnosticsAsync(document, new TAnalyzer()).ConfigureAwait(false);
        Assert.NotEmpty(diagnostics);

        var chosen = (await GetActionsAsync(provider, document, diagnostics).ConfigureAwait(false))
            .FirstOrDefault(action => action.Title == actionTitle);
        Assert.NotNull(chosen);
        Assert.NotNull(chosen.EquivalenceKey);

        var fixAll = await GetFixAllAsync(provider, document, diagnostics, chosen.EquivalenceKey).ConfigureAwait(false);
        Assert.NotNull(fixAll);

        Assert.Equal(expected, await ApplyAsync(fixAll, document).ConfigureAwait(false));
    }

    /// <summary>
    /// Applies the one action offered for the source's single diagnostic the way a host does (through the action's
    /// operations, which run the host's clean-up pass over the edit) and compares the text.
    /// </summary>
    public static async Task VerifyAppliedFixAsync(string source, string expected)
    {
        using var workspace = new AdhocWorkspace();
        var document = AddDocument(workspace, source);
        var diagnostics = await GetDiagnosticsAsync(document, new TAnalyzer()).ConfigureAwait(false);
        var action = Assert.Single(await GetActionsAsync(new TCodeFix(), document, diagnostics).ConfigureAwait(false));

        Assert.Equal(expected, await ApplyAsync(action, document).ConfigureAwait(false));
    }

    /// <summary>The title and equivalence key of every action offered for the source's diagnostics, in order.</summary>
    public static async Task<IReadOnlyList<(string Title, string? EquivalenceKey)>> GetOfferedActionsAsync(string source)
    {
        using var workspace = new AdhocWorkspace();
        var document = AddDocument(workspace, source);
        var diagnostics = await GetDiagnosticsAsync(document, new TAnalyzer()).ConfigureAwait(false);
        var actions = await GetActionsAsync(new TCodeFix(), document, diagnostics).ConfigureAwait(false);
        return actions.Select(action => (action.Title, action.EquivalenceKey)).ToList();
    }

    /// <summary>
    /// Asks the provider's Fix All provider for a fix with no equivalence key, which is what a tool does when the
    /// action it started from has none. Returns the changed text, or null when no fix is offered.
    /// </summary>
    public static async Task<string?> FixAllWithoutKeyAsync(string source)
    {
        using var workspace = new AdhocWorkspace();
        var document = AddDocument(workspace, source);
        var diagnostics = await GetDiagnosticsAsync(document, new TAnalyzer()).ConfigureAwait(false);
        Assert.NotEmpty(diagnostics);

        var fixAll = await GetFixAllAsync(new TCodeFix(), document, diagnostics, equivalenceKey: null).ConfigureAwait(false);
        return fixAll is null ? null : await ApplyAsync(fixAll, document).ConfigureAwait(false);
    }

    private static Document AddDocument(AdhocWorkspace workspace, string source)
    {
        var references = CSharpTestOptions.Default.MetadataReferences.Concat(new[]
        {
            MetadataReference.CreateFromFile(typeof(Option<>).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(ILogger).Assembly.Location),
        });
        // The analyzer's own rules are turned on, so one that is off by default (TFT001) reports too.
        var enabled = new TAnalyzer().SupportedDiagnostics.ToDictionary(descriptor => descriptor.Id, _ => ReportDiagnostic.Warn);
        var project = workspace.AddProject("Test", LanguageNames.CSharp)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary).WithSpecificDiagnosticOptions(enabled))
            .WithParseOptions(new CSharpParseOptions(LanguageVersion.Preview))
            .WithMetadataReferences(references);
        return project.AddDocument("Test.cs", source);
    }

    private static async Task<List<CodeAction>> GetActionsAsync(CodeFixProvider provider, Document document, ImmutableArray<Diagnostic> diagnostics)
    {
        var actions = new List<CodeAction>();
        foreach (var diagnostic in diagnostics.OrderBy(diagnostic => diagnostic.Location.SourceSpan.Start))
        {
            var context = new CodeFixContext(document, diagnostic, (action, _) => actions.Add(action), CancellationToken.None);
            await provider.RegisterCodeFixesAsync(context).ConfigureAwait(false);
        }

        return actions;
    }

    private static Task<CodeAction?> GetFixAllAsync(CodeFixProvider provider, Document document, ImmutableArray<Diagnostic> diagnostics, string? equivalenceKey) =>
        provider.GetFixAllProvider()!.GetFixAsync(new FixAllContext(
            document,
            provider,
            FixAllScope.Document,
            equivalenceKey!,
            provider.FixableDiagnosticIds,
            new Provider(diagnostics),
            CancellationToken.None));

    private static async Task<string> ApplyAsync(CodeAction action, Document document)
    {
        var operations = await action.GetOperationsAsync(CancellationToken.None).ConfigureAwait(false);
        var changed = operations.OfType<ApplyChangesOperation>().Single().ChangedSolution.GetDocument(document.Id)!;
        return (await changed.GetTextAsync().ConfigureAwait(false)).ToString();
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
