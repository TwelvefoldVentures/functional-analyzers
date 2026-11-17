using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Twelvefold.FunctionalAnalyzers.Helpers;

/// <summary>
/// The rule every code fix follows for preprocessor directives: no fix when the code it rewrites holds one.
/// <para>
/// A directive inside the rewritten code is an <c>#if</c> branch that belongs to another build configuration, or a
/// <c>#pragma</c>, <c>#nullable</c>, <c>#line</c> or <c>#region</c> whose reach depends on where it sits. A fix
/// that rebuilds that code either loses the directive or converts only the branch that is active while it runs,
/// and <see cref="CompileCheck"/> can't tell: it compiles one configuration, and inactive code isn't compiled
/// at all. Carrying directives across was tried per fix and kept missing a path, so the fixes stay out instead.
/// The diagnostic still reports.
/// </para>
/// <para>
/// The same blind spot reaches further than the rewritten code. A directive directly behind it can hold the rest
/// of the expression for another configuration (<see cref="After"/>). And the checks that decide whether a fix
/// keeps the program's behavior (is there a catch, a lock) read syntax nodes, where an inactive branch is no
/// code at all (<see cref="ConditionalInMemberAround"/>).
/// </para>
/// </summary>
internal static class Directives
{
    /// <summary>
    /// True when a directive sits inside <paramref name="node"/>, after its first token starts. Directives in
    /// front of the node (the leading trivia of its first token, such as an <c>#endif</c> or <c>#pragma</c> on the
    /// line above a statement) don't count: a fix that replaces the node keeps that trivia where it is. The
    /// disabled text of an inactive branch always comes with the directive that opens it.
    /// </summary>
    public static bool Inside(SyntaxNode node)
    {
        if (!node.ContainsDirectives)
        {
            return false;
        }

        var start = node.SpanStart;
        foreach (var trivia in node.DescendantTrivia())
        {
            if (trivia.IsDirective && trivia.SpanStart >= start)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when a directive directly follows <paramref name="node"/>: it sits in front of the next token. An
    /// inactive <c>#if</c> block there can continue the expression ("task.Result #if X .IfNone(0) #endif ;"), and
    /// the rewritten expression isn't what that continuation was written for.
    /// </summary>
    public static bool After(SyntaxNode node) =>
        node.GetLastToken().GetNextToken().LeadingTrivia.Any(trivia => trivia.IsDirective);

    /// <summary>
    /// True when the member around <paramref name="node"/> (the method, constructor, property or field
    /// declaration with its lambdas and local functions) contains an <c>#if</c>, <c>#elif</c>, <c>#else</c> or
    /// <c>#endif</c>. Such a member has code the fix can't see: a catch or a lock in a branch that is inactive
    /// while the fix runs is only text. Directives in front of the member (an <c>#endif</c> that closes a block
    /// around the member before it) don't count, and other members aren't read.
    /// <para>
    /// For top-level statements the whole file counts, with the types declared in it. The statements have no
    /// closing brace, so a block that is switched off behind them is trivia of whatever comes next, a type or
    /// the end of the file, and can't be told from a block around that type.
    /// </para>
    /// </summary>
    public static bool ConditionalInMemberAround(SyntaxNode node)
    {
        var member = node.AncestorsAndSelf().FirstOrDefault(ancestor => ancestor
            is CompilationUnitSyntax
            or (MemberDeclarationSyntax and not GlobalStatementSyntax));
        if (member is null || !member.ContainsDirectives)
        {
            return false;
        }

        if (member is CompilationUnitSyntax)
        {
            return member.DescendantTrivia().Any(IsConditional);
        }

        var start = member.SpanStart;
        return member
            .DescendantTrivia(child => child == member || child is not BaseTypeDeclarationSyntax)
            .Any(trivia => trivia.SpanStart >= start && IsConditional(trivia));
    }

    private static bool IsConditional(SyntaxTrivia trivia) =>
        trivia.IsKind(SyntaxKind.IfDirectiveTrivia)
        || trivia.IsKind(SyntaxKind.ElifDirectiveTrivia)
        || trivia.IsKind(SyntaxKind.ElseDirectiveTrivia)
        || trivia.IsKind(SyntaxKind.EndIfDirectiveTrivia);
}
