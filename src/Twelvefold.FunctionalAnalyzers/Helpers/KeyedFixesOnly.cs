using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;

namespace Twelvefold.FunctionalAnalyzers.Helpers;

/// <summary>
/// The batch fixer, except that a Fix All without an equivalence key does nothing.
/// <para>
/// <c>dotnet format</c> starts Fix All from the action of whichever diagnostic it picks (not the first in source
/// order) and passes that action's key on. When the provider has no action there the key is missing; when its action
/// has no key, the key is missing too, and the batch fixer treats a missing key as a key like any other: it would
/// apply every key-less action in bulk, with no title shown. For a fix that drops an exception that is the one thing
/// that must not happen, so a provider that keys every action it means to be applied in bulk uses this to make sure
/// nothing else ever is.
/// </para>
/// </summary>
internal sealed class KeyedFixesOnly : FixAllProvider
{
    public static readonly KeyedFixesOnly Instance = new();

    private KeyedFixesOnly()
    {
    }

    public override IEnumerable<FixAllScope> GetSupportedFixAllScopes() =>
        WellKnownFixAllProviders.BatchFixer.GetSupportedFixAllScopes();

    public override Task<CodeAction?> GetFixAsync(FixAllContext fixAllContext) =>
        fixAllContext.CodeActionEquivalenceKey is null
            ? Task.FromResult<CodeAction?>(null)
            : WellKnownFixAllProviders.BatchFixer.GetFixAsync(fixAllContext);
}
