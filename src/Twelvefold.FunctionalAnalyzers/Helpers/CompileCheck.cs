using Microsoft.CodeAnalysis;

namespace Twelvefold.FunctionalAnalyzers.Helpers;

/// <summary>
/// Checks a code fix's result with the compiler before the fix is offered. C# has many rules about where
/// await is legal and what a lambda can capture, and copying them by hand into each fix kept missing cases.
/// <para>
/// This sees the errors the semantic model reports: syntax, binding and flow analysis. It doesn't see errors
/// the compiler only reports while lowering during emit, such as CS4007 (a ref struct live across an await).
/// A fix that can cause one of those still needs its own check.
/// </para>
/// </summary>
internal sealed class CompileCheck
{
    private readonly Document _original;
    private Dictionary<string, int>? _before;

    private CompileCheck(Document original) => _original = original;

    /// <summary>A check against <paramref name="original"/>. Its errors are counted once, on first use.</summary>
    public static CompileCheck For(Document original) => new(original);

    /// <summary>
    /// True when <paramref name="changed"/> has an error that the original document doesn't. Errors are compared
    /// as counts per diagnostic ID across the document, so errors the code already had don't block a fix. An edit
    /// that removes one error and adds another with the same ID passes; that trade doesn't happen in these fixes.
    /// </summary>
    public async Task<bool> AddsErrorsAsync(Document changed, CancellationToken cancellationToken)
    {
        _before ??= await CountErrorsAsync(_original, cancellationToken).ConfigureAwait(false);
        var after = await CountErrorsAsync(changed, cancellationToken).ConfigureAwait(false);

        foreach (var pair in after)
        {
            if (!_before.TryGetValue(pair.Key, out var count) || pair.Value > count)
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
