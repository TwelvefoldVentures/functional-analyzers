using System.Collections.Immutable;
using System.Composition;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Rename;
using Twelvefold.FunctionalAnalyzers.Helpers;

namespace Twelvefold.FunctionalAnalyzers.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(TestMethodNamingCodeFixProvider))]
[Shared]
public sealed class TestMethodNamingCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(RuleIdentifiers.TestMethodNaming);

    public override FixAllProvider GetFixAllProvider() => UniqueNamesFixAll.Instance;

    /// <summary>
    /// The batch fixer, over the diagnostics whose new name no earlier one in the same type takes. Each rename is
    /// checked on its own, against the code as it is: <c>Adds_Item</c> and <c>Adds_item</c> both pass, because
    /// neither <c>AddsItem</c> exists yet, and renaming both declares it twice (CS0111). The first in source
    /// order gets the name; the other keeps its diagnostic, and its own fix is then refused because the name is
    /// taken. Overloads that would share a name are held back the same way: two renames are never judged
    /// together.
    /// </summary>
    private sealed class UniqueNamesFixAll : FixAllProvider
    {
        public static readonly UniqueNamesFixAll Instance = new();

        /// <summary>
        /// Not "containing member" or "containing type": those need the span of the request, which a rebuilt
        /// request can't carry (FixAllContext doesn't expose it), so they would fix the whole document instead.
        /// </summary>
        public override IEnumerable<FixAllScope> GetSupportedFixAllScopes() =>
            new[] { FixAllScope.Document, FixAllScope.Project, FixAllScope.Solution };

        /// <summary>
        /// A request without an equivalence key (dotnet format, when the first diagnostic it finds has no fix) is
        /// taken to mean this provider's one kind of fix, as in <see cref="OneKindFixAll"/>.
        /// </summary>
        public override Task<CodeAction?> GetFixAsync(FixAllContext fixAllContext)
        {
            var diagnostics = new FirstOfEachName(fixAllContext);
            var key = fixAllContext.CodeActionEquivalenceKey ?? nameof(TestMethodNamingCodeFixProvider);
            var context = fixAllContext.Document is { } document
                ? new FixAllContext(document, fixAllContext.CodeFixProvider, fixAllContext.Scope, key, fixAllContext.DiagnosticIds, diagnostics, fixAllContext.CancellationToken)
                : new FixAllContext(fixAllContext.Project, fixAllContext.CodeFixProvider, fixAllContext.Scope, key, fixAllContext.DiagnosticIds, diagnostics, fixAllContext.CancellationToken);
            return WellKnownFixAllProviders.BatchFixer.GetFixAsync(context);
        }
    }

    /// <summary>
    /// Hands out the diagnostics of the original request, without those whose new name an earlier one in the
    /// same type already takes. Which one is earlier is decided once, over every diagnostic in the request, so
    /// the answer doesn't depend on which document is asked first (a partial type spans several).
    /// </summary>
    private sealed class FirstOfEachName : FixAllContext.DiagnosticProvider
    {
        private readonly FixAllContext _original;
        private readonly Lazy<Task<HashSet<(SyntaxTree Tree, int Start)>>> _held;

        public FirstOfEachName(FixAllContext original)
        {
            _original = original;
            _held = new Lazy<Task<HashSet<(SyntaxTree, int)>>>(HeldBackAsync);
        }

        // FixAllContext's own methods take no token (they use the original request's), so the one passed here
        // is checked before each call.
        public override async Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await WithoutHeldAsync(await _original.GetDocumentDiagnosticsAsync(document).ConfigureAwait(false)).ConfigureAwait(false);
        }

        public override async Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await WithoutHeldAsync(await _original.GetProjectDiagnosticsAsync(project).ConfigureAwait(false)).ConfigureAwait(false);
        }

        public override async Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await WithoutHeldAsync(await _original.GetAllDiagnosticsAsync(project).ConfigureAwait(false)).ConfigureAwait(false);
        }

        private async Task<IEnumerable<Diagnostic>> WithoutHeldAsync(IEnumerable<Diagnostic> diagnostics)
        {
            var held = await _held.Value.ConfigureAwait(false);
            return diagnostics.Where(diagnostic => !held.Contains(Key(diagnostic))).ToList();
        }

        private static (SyntaxTree Tree, int Start) Key(Diagnostic diagnostic) =>
            (diagnostic.Location.SourceTree!, diagnostic.Location.SourceSpan.Start);

        private async Task<HashSet<(SyntaxTree, int)>> HeldBackAsync()
        {
            var cancellationToken = _original.CancellationToken;
            var projects = _original.Scope == FixAllScope.Solution
                ? _original.Solution.Projects
                : new[] { _original.Project };

            var held = new HashSet<(SyntaxTree, int)>();
            foreach (var project in projects)
            {
                var diagnostics = _original.Scope is FixAllScope.Document && _original.Document is { } document
                    ? await _original.GetDocumentDiagnosticsAsync(document).ConfigureAwait(false)
                    : await _original.GetAllDiagnosticsAsync(project).ConfigureAwait(false);
                var compilation = await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
                if (compilation is null)
                {
                    continue;
                }

                var claimed = new HashSet<(ISymbol Type, string Name)>(new TypeAndNameComparer());
                foreach (var diagnostic in diagnostics
                    .Where(diagnostic => diagnostic.Id == RuleIdentifiers.TestMethodNaming && diagnostic.Location.SourceTree is not null)
                    .OrderBy(diagnostic => diagnostic.Location.SourceTree!.FilePath, StringComparer.Ordinal)
                    .ThenBy(diagnostic => diagnostic.Location.SourceSpan.Start))
                {
                    var tree = diagnostic.Location.SourceTree!;
                    if (!compilation.ContainsSyntaxTree(tree))
                    {
                        continue;
                    }

                    var root = await tree.GetRootAsync(cancellationToken).ConfigureAwait(false);
                    var method = root.FindToken(diagnostic.Location.SourceSpan.Start).Parent?.FirstAncestorOrSelf<MethodDeclarationSyntax>();
                    var type = method is null ? null : compilation.GetSemanticModel(tree).GetDeclaredSymbol(method, cancellationToken)?.ContainingType;
                    if (method is null || type is null)
                    {
                        continue;
                    }

                    // Only a method whose own rename can work claims the name: a valid identifier that no member
                    // of the type has yet. One whose fix is refused would otherwise hold back a later method that
                    // can take the name (as an overload, say) on every run.
                    var newName = ConvertToPascalCase(method.Identifier.ValueText);
                    if (!IsUsableName(newName) || !type.GetMembers(newName).IsEmpty)
                    {
                        continue;
                    }

                    if (!claimed.Add((type, newName)))
                    {
                        held.Add(Key(diagnostic));
                    }
                }
            }

            return held;
        }

        private sealed class TypeAndNameComparer : IEqualityComparer<(ISymbol Type, string Name)>
        {
            public bool Equals((ISymbol Type, string Name) x, (ISymbol Type, string Name) y) =>
                SymbolEqualityComparer.Default.Equals(x.Type, y.Type) && string.Equals(x.Name, y.Name, StringComparison.Ordinal);

            public int GetHashCode((ISymbol Type, string Name) obj) =>
                (SymbolEqualityComparer.Default.GetHashCode(obj.Type) * 31) + StringComparer.Ordinal.GetHashCode(obj.Name);
        }
    }

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null)
        {
            return;
        }

        var diagnostic = context.Diagnostics.First();
        var diagnosticSpan = diagnostic.Location.SourceSpan;

        var methodDeclaration = root.FindToken(diagnosticSpan.Start)
            .Parent?
            .AncestorsAndSelf()
            .OfType<MethodDeclarationSyntax>()
            .FirstOrDefault();

        if (methodDeclaration is null)
        {
            return;
        }

        // ValueText drops a verbatim @ ("@class_name" is the name class_name).
        var newName = ConvertToPascalCase(methodDeclaration.Identifier.ValueText);
        if (!IsUsableName(newName))
        {
            return; // "_404_X" would start with a digit, and "_" or "__" leaves nothing
        }

        // Renamer returns a solution even when the new name clashes (for example with an existing AddsItem test,
        // CS0111), so the result goes through the compiler before the fix is offered. A clash is reported in one of
        // the type's own files, which for a partial type may be a file the rename didn't touch.
        var renamed = await RenameMethodAsync(context.Document, methodDeclaration, newName, context.CancellationToken).ConfigureAwait(false);
        var solution = context.Document.Project.Solution;
        if (renamed == solution
            || await CompileCheck.AddsErrorsAsync(solution, renamed, await TypeDocumentsAsync(context.Document, methodDeclaration, context.CancellationToken).ConfigureAwait(false), context.CancellationToken).ConfigureAwait(false))
        {
            return;
        }

        context.RegisterCodeFix(
            CodeAction.Create(
                title: $"Rename to '{newName}'",
                createChangedSolution: _ => Task.FromResult(renamed),
                equivalenceKey: nameof(TestMethodNamingCodeFixProvider)),
            diagnostic);
    }

    /// <summary>Every document that declares part of the type the method belongs to.</summary>
    private static async Task<IEnumerable<DocumentId>> TypeDocumentsAsync(
        Document document,
        MethodDeclarationSyntax methodDeclaration,
        CancellationToken cancellationToken)
    {
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        var type = semanticModel?.GetDeclaredSymbol(methodDeclaration, cancellationToken)?.ContainingType;
        if (type is null)
        {
            return Array.Empty<DocumentId>();
        }

        var solution = document.Project.Solution;
        return type.DeclaringSyntaxReferences
            .Select(reference => solution.GetDocumentId(reference.SyntaxTree))
            .OfType<DocumentId>()
            .ToList();
    }

    private static async Task<Solution> RenameMethodAsync(
        Document document,
        MethodDeclarationSyntax methodDeclaration,
        string newName,
        CancellationToken cancellationToken)
    {
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (semanticModel is null)
        {
            return document.Project.Solution;
        }

        var methodSymbol = semanticModel.GetDeclaredSymbol(methodDeclaration, cancellationToken);
        if (methodSymbol is null)
        {
            return document.Project.Solution;
        }

        var solution = document.Project.Solution;
        var newSolution = await Renamer.RenameSymbolAsync(
            solution,
            methodSymbol,
            new SymbolRenameOptions(),
            newName,
            cancellationToken).ConfigureAwait(false);

        return newSolution;
    }

    private static bool IsUsableName(string name) =>
        SyntaxFacts.IsValidIdentifier(name) && SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None;

    private static string ConvertToPascalCase(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return name;
        }

        // Remove underscores and capitalize following non-underscore character
        var builder = new StringBuilder();
        bool capitalizeNext = false;

        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];

            if (c == '_')
            {
                // Skip underscores and mark next non-underscore character for capitalization
                capitalizeNext = true;
                continue;
            }

            if (capitalizeNext)
            {
                builder.Append(char.ToUpperInvariant(c));
                capitalizeNext = false;
            }
            else if (i == 0)
            {
                // Ensure first character is uppercase
                builder.Append(char.ToUpperInvariant(c));
            }
            else
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }
}
