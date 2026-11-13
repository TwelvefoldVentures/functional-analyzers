using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Twelvefold.FunctionalAnalyzers.Helpers;

/// <summary>
/// Checks a code fix's result with the compiler before the fix is offered. C# has many rules about where
/// await is legal, what a lambda can capture and which names clash, and copying them by hand into each fix
/// kept missing cases.
/// <para>
/// This sees the errors the semantic model reports for the edited text, reparsed: syntax, declaration, binding
/// and flow analysis. It doesn't see errors the compiler only reports while lowering during emit, such as CS4007
/// (a ref struct live across an await). A fix that can cause one of those still needs its own check.
/// </para>
/// </summary>
internal static class CompileCheck
{
    // Fix All calls RegisterCodeFixesAsync once per diagnostic on the same document, so count its errors once.
    private static readonly ConditionalWeakTable<Document, Dictionary<string, int>> Baselines = new();

    /// <summary>
    /// True when <paramref name="changed"/> has an error that <paramref name="original"/> doesn't. Errors are
    /// compared as counts per diagnostic ID across the document, so errors the code already had don't block a fix.
    /// An edit that removes one error and adds another with the same ID passes; these fixes don't make that trade.
    /// </summary>
    public static async Task<bool> AddsErrorsAsync(Document original, Document changed, CancellationToken cancellationToken)
    {
        var before = await BaselineAsync(original, cancellationToken).ConfigureAwait(false);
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

    /// <summary>
    /// The same check for a fix that changes a solution (a rename), over every document it changed or added and
    /// every document in <paramref name="alsoCheck"/>. An error can land in a document whose text didn't change:
    /// a clash with a member in another part of a partial type is reported on whichever declaration comes later.
    /// </summary>
    public static async Task<bool> AddsErrorsAsync(
        Solution original,
        Solution changed,
        IEnumerable<DocumentId> alsoCheck,
        CancellationToken cancellationToken)
    {
        var documentIds = new HashSet<DocumentId>(alsoCheck);
        foreach (var projectChanges in changed.GetChanges(original).GetProjectChanges())
        {
            documentIds.UnionWith(projectChanges.GetChangedDocuments());
            documentIds.UnionWith(projectChanges.GetAddedDocuments());
        }

        foreach (var documentId in documentIds)
        {
            var after = changed.GetDocument(documentId);
            if (after is null)
            {
                continue;
            }

            var before = original.GetDocument(documentId);
            var addsErrors = before is null
                ? (await CountErrorsAsync(after, cancellationToken).ConfigureAwait(false)).Count > 0
                : await AddsErrorsAsync(before, after, cancellationToken).ConfigureAwait(false);
            if (addsErrors)
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<Dictionary<string, int>> BaselineAsync(Document document, CancellationToken cancellationToken)
    {
        if (Baselines.TryGetValue(document, out var cached))
        {
            return cached;
        }

        var counts = await CountErrorsAsync(document, cancellationToken).ConfigureAwait(false);
        return Baselines.GetValue(document, _ => counts);
    }

    private static async Task<Dictionary<string, int>> CountErrorsAsync(Document document, CancellationToken cancellationToken)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);

        // Check what the user will get, the text, not the edited tree. An edit can put in a token whose text
        // doesn't parse as that token (a renamed identifier "404Name"), or copy a directive as trivia (#endif),
        // and the edited tree reports no error for either. Document.WithText with the same text keeps the tree
        // (an incremental parse with no changes), so the text is parsed here.
        var tree = await document.GetSyntaxTreeAsync(cancellationToken).ConfigureAwait(false);
        var compilation = await document.Project.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
        if (tree is null || compilation is null)
        {
            return counts;
        }

        var text = await tree.GetTextAsync(cancellationToken).ConfigureAwait(false);
        var reparsed = CSharpSyntaxTree.ParseText(text, (CSharpParseOptions)tree.Options, tree.FilePath, cancellationToken);
        var semanticModel = compilation.ReplaceSyntaxTree(tree, reparsed).GetSemanticModel(reparsed);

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
