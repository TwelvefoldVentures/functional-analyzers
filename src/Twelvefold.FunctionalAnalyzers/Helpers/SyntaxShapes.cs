using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Twelvefold.FunctionalAnalyzers.Helpers;

/// <summary>Syntax questions the analyzers and code fixes share.</summary>
internal static class SyntaxShapes
{
    /// <summary>
    /// A comment of any kind. "///" and "/** */" are documentation-comment trivia when the parser reads doc
    /// comments, wherever they stand.
    /// </summary>
    public static bool IsComment(SyntaxTrivia trivia) =>
        trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
        || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
        || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
        || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

    /// <summary>
    /// The edge of the function a node runs in, walking up: a lambda, an anonymous method, a local function or a
    /// member. Top-level statements aren't one: they are a single function, and each sits in its own
    /// <see cref="GlobalStatementSyntax"/>.
    /// </summary>
    public static bool IsFunctionBoundary(SyntaxNode node) =>
        node is AnonymousFunctionExpressionSyntax
            or LocalFunctionStatementSyntax
            or (MemberDeclarationSyntax and not GlobalStatementSyntax);

    /// <summary>
    /// The nearest lambda, anonymous method, local function or member around <paramref name="node"/>; for code in
    /// top-level statements, the <see cref="GlobalStatementSyntax"/> that holds it.
    /// </summary>
    public static SyntaxNode? FunctionAround(SyntaxNode node) =>
        node.Ancestors().FirstOrDefault(ancestor => ancestor
            is AnonymousFunctionExpressionSyntax
            or LocalFunctionStatementSyntax
            or MemberDeclarationSyntax);

    /// <summary>
    /// The member around <paramref name="node"/> (the method, constructor, property or field declaration, with its
    /// lambdas and local functions), or the compilation unit for top-level statements.
    /// </summary>
    public static SyntaxNode? MemberAround(SyntaxNode node) =>
        node.AncestorsAndSelf().FirstOrDefault(ancestor => ancestor
            is CompilationUnitSyntax
            or (MemberDeclarationSyntax and not GlobalStatementSyntax));
}
