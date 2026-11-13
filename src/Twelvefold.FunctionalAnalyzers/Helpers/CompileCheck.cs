using Microsoft.CodeAnalysis;

namespace Twelvefold.FunctionalAnalyzers.Helpers;

/// <summary>
/// Checks a code fix's result with the compiler before the fix is offered. C# has many rules about where
/// await is legal and what a lambda can capture, and copying them by hand into each fix kept missing cases.
/// Asking the compiler covers every rule, including ones added in later language versions.
/// </summary>
internal static class CompileCheck
{
    /// <summary>
    /// True when <paramref name="changed"/> has an error that <paramref name="original"/> doesn't. Errors are
    /// compared as counts per diagnostic ID across the document, so errors the code already had don't block a fix.
    /// </summary>
    public static async Task<bool> AddsErrorsAsync(Document original, Document changed, CancellationToken cancellationToken)
    {
        var before = await CountErrorsAsync(original, cancellationToken).ConfigureAwait(false);
        var after = await CountErrorsAsync(changed, cancellationToken).ConfigureAwait(false);

        foreach (var pair in after)
        {
            if (!before.TryGetValue(pair.Key, out var count) || pair.Value > count)
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<Dictionary<string, int>> CountErrorsAsync(Document document, CancellationToken cancellationToken)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (semanticModel is null)
        {
            return counts;
        }

        foreach (var diagnostic in semanticModel.GetDiagnostics(cancellationToken: cancellationToken))
        {
            if (diagnostic.Severity == DiagnosticSeverity.Error)
            {
                counts[diagnostic.Id] = counts.TryGetValue(diagnostic.Id, out var count) ? count + 1 : 1;
            }
        }

        return counts;
    }
}
