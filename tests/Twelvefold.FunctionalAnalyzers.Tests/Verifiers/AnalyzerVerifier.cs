using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using LanguageExt;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.Extensions.Logging;
using Roslynator.Testing.CSharp;
using Roslynator.Testing.CSharp.Xunit;

namespace Twelvefold.FunctionalAnalyzers.Tests.Verifiers;

/// <summary>
/// Provides verifier methods for testing analyzers and code fixes using Roslynator.Testing framework.
/// </summary>
/// <remarks>
/// <para>
/// This verifier provides explicit methods for diagnostic verification to avoid fragile heuristics.
/// Use <see cref="VerifyDiagnosticAsync"/> when source contains [|...|] markup indicating expected diagnostics.
/// Use <see cref="VerifyNoDiagnosticAsync"/> when verifying that no diagnostics are raised.
/// </para>
/// </remarks>
[SuppressMessage("Design", "CA1000:DoNotDeclareStaticMembersOnGenericTypes", Justification = "Generic test verifier pattern shared across analyzer tests.")]
[SuppressMessage("Minor Code Smell", "S2743:Static fields should not be used in generic types", Justification = "Static options and descriptors are intentionally shared per generic instantiation for test efficiency.")]
internal static class AnalyzerVerifier<TAnalyzer, TCodeFix>
    where TAnalyzer : DiagnosticAnalyzer, new()
    where TCodeFix : CodeFixProvider, new()
{
    /// <summary>
    /// Gets all diagnostic descriptors supported by the analyzer.
    /// </summary>
    private static ImmutableArray<DiagnosticDescriptor> SupportedDescriptors { get; } =
        new TAnalyzer().SupportedDiagnostics;

    /// <summary>
    /// Gets the default test options with required reference assemblies.
    /// </summary>
    private static CSharpTestOptions DefaultTestOptions { get; } = CSharpTestOptions.Default
        .WithMetadataReferences(CSharpTestOptions.Default.MetadataReferences.Concat(new[]
        {
            MetadataReference.CreateFromFile(typeof(Option<>).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(ILogger).Assembly.Location)
        }))
        .AddAllowedCompilerDiagnosticId("CS1591"); // Missing XML comment - allowed globally as it's not relevant to analyzer tests

    /// <summary>
    /// Gets a diagnostic descriptor by its ID.
    /// </summary>
    /// <param name="diagnosticId">The diagnostic ID to look up.</param>
    /// <returns>The diagnostic descriptor with the specified ID.</returns>
    /// <exception cref="InvalidOperationException">Thrown when no descriptor with the specified ID is found.</exception>
    public static DiagnosticDescriptor GetDescriptor(string diagnosticId) =>
        SupportedDescriptors.SingleOrDefault(d => d.Id == diagnosticId)
        ?? throw new InvalidOperationException(
            $"Analyzer {typeof(TAnalyzer).Name} does not support diagnostic '{diagnosticId}'. " +
            $"Supported diagnostics: {string.Join(", ", SupportedDescriptors.Select(d => d.Id))}");

    /// <summary>
    /// Gets the primary diagnostic descriptor for this analyzer.
    /// </summary>
    /// <param name="diagnosticId">Optional diagnostic ID. If not specified, uses the first supported diagnostic.</param>
    /// <returns>The diagnostic descriptor to use for verification.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the analyzer has no supported diagnostics.</exception>
    private static DiagnosticDescriptor GetPrimaryDescriptor(string? diagnosticId = null)
    {
        if (diagnosticId is not null)
        {
            return GetDescriptor(diagnosticId);
        }

        if (SupportedDescriptors.Length == 0)
        {
            throw new InvalidOperationException(
                $"Analyzer {typeof(TAnalyzer).Name} has no supported diagnostics.");
        }

        if (SupportedDescriptors.Length > 1)
        {
            // Log a warning but don't fail - this allows tests to work while highlighting the issue
            System.Diagnostics.Debug.WriteLine(
                $"Warning: Analyzer {typeof(TAnalyzer).Name} supports multiple diagnostics " +
                $"({string.Join(", ", SupportedDescriptors.Select(d => d.Id))}). " +
                $"Consider specifying the diagnostic ID explicitly.");
        }

        return SupportedDescriptors[0];
    }

    /// <summary>
    /// Gets test options, adding specific allowed compiler diagnostics if needed.
    /// </summary>
    /// <param name="allowedDiagnosticIds">Additional compiler diagnostic IDs to allow for this specific test.</param>
    private static CSharpTestOptions GetTestOptions(DiagnosticDescriptor descriptor, params string[] allowedDiagnosticIds)
    {
        // Turn the rule on explicitly so rules that are off by default (TFT001) are still exercised.
        var options = DefaultTestOptions.AddConfigOption($"dotnet_diagnostic.{descriptor.Id}.severity", "warning");
        foreach (var id in allowedDiagnosticIds)
        {
            options = options.AddAllowedCompilerDiagnosticId(id);
        }
        return options;
    }

    /// <summary>
    /// Verifies that the analyzer produces expected diagnostics at locations marked with [|...|] syntax.
    /// </summary>
    /// <param name="source">Source code with diagnostic locations marked using [|...|] syntax.</param>
    /// <param name="diagnosticId">Optional diagnostic ID to verify. If not specified, uses the analyzer's primary diagnostic.</param>
    /// <param name="allowedCompilerDiagnostics">Additional compiler diagnostic IDs to allow for this test.</param>
    /// <returns>A task representing the asynchronous verification operation.</returns>
    /// <remarks>
    /// Use this method when the source code contains [|...|] markers indicating where diagnostics are expected.
    /// For tests that verify no diagnostics are raised, use <see cref="VerifyNoDiagnosticAsync"/> instead.
    /// </remarks>
    public static Task VerifyDiagnosticAsync(
        string source,
        string? diagnosticId = null,
        params string[] allowedCompilerDiagnostics)
    {
        var descriptor = GetPrimaryDescriptor(diagnosticId);
        var options = GetTestOptions(descriptor, allowedCompilerDiagnostics);
        var verifier = new TestVerifier(descriptor, options);

        return verifier.VerifyDiagnosticAsync(
            source,
            additionalFiles: null,
            options: options,
            cancellationToken: CancellationToken.None);
    }

    /// <summary>
    /// Verifies that the analyzer produces no diagnostics for the given source code.
    /// </summary>
    /// <param name="source">Source code that should not trigger any diagnostics.</param>
    /// <param name="diagnosticId">Optional diagnostic ID to verify. If not specified, uses the analyzer's primary diagnostic.</param>
    /// <param name="allowedCompilerDiagnostics">Additional compiler diagnostic IDs to allow for this test.</param>
    /// <returns>A task representing the asynchronous verification operation.</returns>
    /// <remarks>
    /// Use this method when verifying that valid code does not trigger false positives.
    /// </remarks>
    public static Task VerifyNoDiagnosticAsync(
        string source,
        string? diagnosticId = null,
        params string[] allowedCompilerDiagnostics)
    {
        var descriptor = GetPrimaryDescriptor(diagnosticId);
        var options = GetTestOptions(descriptor, allowedCompilerDiagnostics);
        var verifier = new TestVerifier(descriptor, options);

        return verifier.VerifyNoDiagnosticAsync(
            source,
            additionalFiles: null,
            options: options,
            cancellationToken: CancellationToken.None);
    }

    /// <summary>
    /// Verifies that the code fix correctly transforms the source code to the expected output.
    /// </summary>
    /// <param name="source">Source code with diagnostic locations marked using [|...|] syntax.</param>
    /// <param name="fixedSource">Expected source code after the code fix is applied.</param>
    /// <param name="diagnosticId">Optional diagnostic ID to verify. If not specified, uses the analyzer's primary diagnostic.</param>
    /// <param name="allowedCompilerDiagnostics">Additional compiler diagnostic IDs to allow for this test.</param>
    /// <returns>A task representing the asynchronous verification operation.</returns>
    public static Task VerifyCodeFixAsync(
        string source,
        string fixedSource,
        string? diagnosticId = null,
        params string[] allowedCompilerDiagnostics)
    {
        var descriptor = GetPrimaryDescriptor(diagnosticId);
        var options = GetTestOptions(descriptor, allowedCompilerDiagnostics);
        var verifier = new TestVerifier(descriptor, options);

        return verifier.VerifyDiagnosticAndFixAsync(
            source,
            fixedSource,
            additionalFiles: null,
            equivalenceKey: null,
            options: options,
            cancellationToken: CancellationToken.None);
    }

    /// <summary>
    /// Verifies the code fix in a project whose <c>.editorconfig</c> sets <paramref name="config"/>
    /// (for example <c>("indent_size", "2")</c>).
    /// </summary>
    public static Task VerifyCodeFixWithConfigAsync(
        string source,
        string fixedSource,
        params (string Key, string Value)[] config)
    {
        var descriptor = GetPrimaryDescriptor();
        var options = GetTestOptions(descriptor);
        foreach (var (key, value) in config)
        {
            options = options.AddConfigOption(key, value);
        }

        var verifier = new TestVerifier(descriptor, options);

        return verifier.VerifyDiagnosticAndFixAsync(
            source,
            fixedSource,
            additionalFiles: null,
            equivalenceKey: null,
            options: options,
            cancellationToken: CancellationToken.None);
    }

    /// <summary>
    /// Verifies that the analyzer reports the marked diagnostic and that no code fix is offered for it.
    /// </summary>
    public static Task VerifyNoFixAsync(
        string source,
        string? diagnosticId = null,
        params string[] allowedCompilerDiagnostics)
    {
        var descriptor = GetPrimaryDescriptor(diagnosticId);
        var options = GetTestOptions(descriptor, allowedCompilerDiagnostics);
        var verifier = new TestVerifier(descriptor, options);

        return verifier.VerifyDiagnosticAndNoFixAsync(
            source,
            additionalFiles: null,
            equivalenceKey: null,
            options: options,
            cancellationToken: CancellationToken.None);
    }

    /// <summary>
    /// Verifies that no code fix is offered when the project also contains <paramref name="otherSources"/>,
    /// each as its own document after <paramref name="source"/>.
    /// </summary>
    public static Task VerifyNoFixWithOtherDocumentsAsync(string source, params string[] otherSources)
    {
        var descriptor = GetPrimaryDescriptor();
        var options = GetTestOptions(descriptor);
        var verifier = new TestVerifier(descriptor, options);

        return verifier.VerifyDiagnosticAndNoFixAsync(
            source,
            additionalFiles: otherSources,
            equivalenceKey: null,
            options: options,
            cancellationToken: CancellationToken.None);
    }

    /// <summary>
    /// Test verifier class that inherits from XunitDiagnosticVerifier to use xUnit assertions.
    /// </summary>
    private sealed class TestVerifier : XunitDiagnosticVerifier<TAnalyzer, TCodeFix>
    {
        private readonly DiagnosticDescriptor _descriptor;
        private readonly CSharpTestOptions _options;

        public TestVerifier(DiagnosticDescriptor descriptor, CSharpTestOptions options)
        {
            _descriptor = descriptor;
            _options = options;
        }

        /// <inheritdoc />
        public override DiagnosticDescriptor Descriptor => _descriptor;

        /// <inheritdoc />
        public override CSharpTestOptions Options => _options;
    }
}
