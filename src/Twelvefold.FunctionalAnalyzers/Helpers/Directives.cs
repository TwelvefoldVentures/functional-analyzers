using Microsoft.CodeAnalysis;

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
}
