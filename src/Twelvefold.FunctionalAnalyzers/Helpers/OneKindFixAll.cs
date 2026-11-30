using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;

namespace Twelvefold.FunctionalAnalyzers.Helpers;

/// <summary>
/// The batch fixer for a provider that offers one kind of fix, under one equivalence key. A Fix All request
/// without a key is taken to mean that kind.
/// <para>
/// An IDE always asks with the key of the action the user picked. <c>dotnet format</c> doesn't pick: it asks the
/// provider for the fix of the first diagnostic in its own list, which isn't source order, and passes that action's
/// key on. When that diagnostic has no fix (a blocking call in a synchronous member, a Match handler with no logger
/// in scope) the key is missing, the batch fixer finds no action with a missing key, and nothing is fixed in the
/// whole solution, with exit code 0. With the key filled in, the diagnostics that have a fix get it and the others
/// stay reported.
/// </para>
/// </summary>
internal sealed class OneKindFixAll : FixAllProvider
{
    private readonly string _equivalenceKey;

    public OneKindFixAll(string equivalenceKey) => _equivalenceKey = equivalenceKey;

    public override IEnumerable<FixAllScope> GetSupportedFixAllScopes() =>
        WellKnownFixAllProviders.BatchFixer.GetSupportedFixAllScopes();

    public override Task<CodeAction?> GetFixAsync(FixAllContext fixAllContext) =>
        WellKnownFixAllProviders.BatchFixer.GetFixAsync(
            fixAllContext.CodeActionEquivalenceKey is null ? WithKey(fixAllContext) : fixAllContext);

    /// <summary>The same request with the key filled in. A context can't be copied, so it is built again.</summary>
    private FixAllContext WithKey(FixAllContext context)
    {
        var diagnostics = new SameDiagnostics(context);
        return context.Document is { } document
            ? new FixAllContext(document, context.CodeFixProvider, context.Scope, _equivalenceKey, context.DiagnosticIds, diagnostics, context.CancellationToken)
            : new FixAllContext(context.Project, context.CodeFixProvider, context.Scope, _equivalenceKey, context.DiagnosticIds, diagnostics, context.CancellationToken);
    }

    /// <summary>Hands out the diagnostics of the original request.</summary>
    private sealed class SameDiagnostics : FixAllContext.DiagnosticProvider
    {
        private readonly FixAllContext _original;

        public SameDiagnostics(FixAllContext original) => _original = original;

        // FixAllContext's own methods take no token (they use the original request's), so the one passed here
        // is checked before each call.
        public override async Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await _original.GetDocumentDiagnosticsAsync(document).ConfigureAwait(false);
        }

        public override async Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await _original.GetProjectDiagnosticsAsync(project).ConfigureAwait(false);
        }

        public override async Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await _original.GetAllDiagnosticsAsync(project).ConfigureAwait(false);
        }
    }
}
