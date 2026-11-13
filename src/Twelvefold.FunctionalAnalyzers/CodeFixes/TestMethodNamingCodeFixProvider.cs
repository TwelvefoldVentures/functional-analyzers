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

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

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
        if (!SyntaxFacts.IsValidIdentifier(newName) || SyntaxFacts.GetKeywordKind(newName) != SyntaxKind.None)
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
