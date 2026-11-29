using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Text;
using Twelvefold.FunctionalAnalyzers.Analyzers;
using Twelvefold.FunctionalAnalyzers.Helpers;
using Twelvefold.FunctionalAnalyzers.Tests.Verifiers;
using Xunit;

namespace Twelvefold.FunctionalAnalyzers.Tests.Helpers;

// D6: dotnet format starts Fix All from the first diagnostic's action and passes its key. A key-less action matches
// every other key-less action, so the plain batch fixer would apply one in bulk with no title shown. KeyedFixesOnly
// refuses a Fix All without a key, so that can't happen even if a provider registers a key-less action by mistake.
[Trait("Category", "Unit")]
public class KeyedFixesOnlyTests
{
    private const string Source = @"using System;
using LanguageExt;

public class Sample
{
    public Option<int> Lookup(int id) => throw new InvalidOperationException(""a"");
    public Option<int> Find(int id) => throw new InvalidOperationException(""b"");
}";

    [Fact]
    public async Task FixAllWithoutAKeyIsRefused()
    {
        var changed = await FixAllVerifier<ThrowInFunctionalReturnAnalyzer, GuardedProvider>.FixAllWithoutKeyAsync(Source).ConfigureAwait(true);

        Assert.Null(changed);
    }

    // The same provider with the plain batch fixer: the key-less action is applied to every diagnostic. This is what
    // the guard prevents, and it shows the test above would fail without it.
    [Fact]
    public async Task WithoutTheGuardTheKeyLessActionIsAppliedInBulk()
    {
        var changed = await FixAllVerifier<ThrowInFunctionalReturnAnalyzer, UnguardedProvider>.FixAllWithoutKeyAsync(Source).ConfigureAwait(true);

        Assert.NotNull(changed);
        Assert.Equal(2, CountMarkers(changed));
    }

    [Fact]
    public async Task FixAllWithAKeyIsPassedOnToTheBatchFixer()
    {
        var provider = new GuardedProvider(equivalenceKey: "kind");
        using var workspace = new AdhocWorkspace();
        var document = workspace.AddProject("Test", LanguageNames.CSharp).AddDocument("Test.cs", "class C { }");
        var diagnostics = ImmutableArray.Create(Diagnostic.Create(
            new DiagnosticDescriptor("TFP001", "t", "m", "c", DiagnosticSeverity.Warning, isEnabledByDefault: true),
            Location.Create((await document.GetSyntaxTreeAsync(TestContext.Current.CancellationToken).ConfigureAwait(true))!, new TextSpan(0, 5))));

        var fixAll = await KeyedFixesOnly.Instance.GetFixAsync(new FixAllContext(
            document, provider, FixAllScope.Document, "kind", provider.FixableDiagnosticIds,
            new Diagnostics(diagnostics), TestContext.Current.CancellationToken)).ConfigureAwait(true);

        Assert.NotNull(fixAll);
        var operations = await fixAll.GetOperationsAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        var text = (await operations.OfType<ApplyChangesOperation>().Single().ChangedSolution.GetDocument(document.Id)!.GetTextAsync(TestContext.Current.CancellationToken).ConfigureAwait(true)).ToString();
        Assert.Equal(1, CountMarkers(text));
    }

    private static int CountMarkers(string text) => text.Split("/*fixed*/").Length - 1;

    private sealed class Diagnostics : FixAllContext.DiagnosticProvider
    {
        private readonly ImmutableArray<Diagnostic> _diagnostics;

        public Diagnostics(ImmutableArray<Diagnostic> diagnostics) => _diagnostics = diagnostics;

        public override Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Diagnostic>>(_diagnostics);

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Diagnostic>>(Array.Empty<Diagnostic>());

        public override Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Diagnostic>>(_diagnostics);
    }
}

internal sealed class GuardedProvider : KeyLessProvider
{
    public GuardedProvider()
    {
    }

    public GuardedProvider(string equivalenceKey)
        : base(equivalenceKey)
    {
    }

    public override FixAllProvider GetFixAllProvider() => KeyedFixesOnly.Instance;
}

[SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "FixAllVerifier creates it through new().")]
internal sealed class UnguardedProvider : KeyLessProvider
{
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;
}

/// <summary>Registers one action for every TFP001 diagnostic that marks the diagnostic's start; no key by default.</summary>
internal abstract class KeyLessProvider : CodeFixProvider
{
    private readonly string? _equivalenceKey;

    protected KeyLessProvider(string? equivalenceKey = null) => _equivalenceKey = equivalenceKey;

    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create("TFP001");

    public override Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var document = context.Document;
        var start = context.Span.Start;
        context.RegisterCodeFix(
            CodeAction.Create(
                "Mark",
                async cancellationToken =>
                {
                    var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
                    return document.WithText(text.WithChanges(new TextChange(new TextSpan(start, 0), "/*fixed*/")));
                },
                _equivalenceKey),
            context.Diagnostics);
        return Task.CompletedTask;
    }
}
