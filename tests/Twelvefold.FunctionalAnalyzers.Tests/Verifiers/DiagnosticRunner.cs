using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Roslynator.Testing.CSharp;

namespace Twelvefold.FunctionalAnalyzers.Tests.Verifiers;

/// <summary>Runs one analyzer over a source and returns its diagnostics, for checks Roslynator.Testing doesn't make (the message text).</summary>
internal static class DiagnosticRunner
{
    public static Task<ImmutableArray<Diagnostic>> GetDiagnosticsWithLanguageExtAsync(DiagnosticAnalyzer analyzer, string source) =>
        GetDiagnosticsAsync(analyzer, source, enable: null, MetadataReference.CreateFromFile(typeof(LanguageExt.Option<>).Assembly.Location));

    public static async Task<ImmutableArray<Diagnostic>> GetDiagnosticsAsync(
        DiagnosticAnalyzer analyzer,
        string source,
        string? enable = null,
        params MetadataReference[] extraReferences)
    {
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
        if (enable is not null)
        {
            options = options.WithSpecificDiagnosticOptions(new Dictionary<string, ReportDiagnostic> { [enable] = ReportDiagnostic.Warn });
        }

        var compilation = CSharpCompilation.Create(
            "Test",
            new[] { CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview)) },
            CSharpTestOptions.Default.MetadataReferences.Concat(extraReferences),
            options);

        return await compilation
            .WithAnalyzers(ImmutableArray.Create(analyzer), new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty))
            .GetAnalyzerDiagnosticsAsync()
            .ConfigureAwait(false);
    }
}
