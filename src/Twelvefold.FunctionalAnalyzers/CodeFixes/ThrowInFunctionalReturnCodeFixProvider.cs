using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Twelvefold.FunctionalAnalyzers.Helpers;

namespace Twelvefold.FunctionalAnalyzers.CodeFixes;

/// <summary>
/// Replaces a throw with a failure value of the member's LanguageExt return type. The generated code
/// uses only LanguageExt APIs present in both v4 and v5:
/// <list type="bullet">
/// <item><c>Either&lt;Error, R&gt;</c>: <c>Left&lt;Error, R&gt;(Error.New(exception))</c>.</item>
/// <item><c>Either&lt;L, R&gt;</c> where the exception converts to <c>L</c>: <c>Left&lt;L, R&gt;(exception)</c>.</item>
/// <item><c>Fin&lt;A&gt;</c>: <c>Error.New(exception)</c> (implicit conversion).</item>
/// <item><c>Option&lt;A&gt;</c>: <c>Option&lt;A&gt;.None</c> (the exception is dropped; the title says so). This one is
/// offered by <see cref="ThrowInOptionReturnCodeFixProvider"/>, which has no Fix All.</item>
/// </list>
/// Any other shape (a custom error type, a rethrow, a throw expression that isn't the returned value, other
/// LanguageExt types) gets no fix; the diagnostic still reports. So does a throw inside a <c>try</c> block with
/// <c>catch</c> clauses in the same function: a return would skip the catch that the throw runs. And so does a
/// throw with a preprocessor directive inside it (see <see cref="Directives"/>).
/// Left and Fin each have their own equivalence key, so Fix All applies one kind. The Option fix drops the
/// exception and is never applied in bulk. A key alone can't keep it out of Fix All: an IDE lists Fix All for every
/// action of a provider that has a Fix All provider (VS Code does, key or no key), so it lives in a provider without one.
/// Names are written in the shortest form that binds at the fix location (respecting usings and using static).
/// The fix is only offered when the edited document compiles (see <see cref="CompileCheck"/>).
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(ThrowInFunctionalReturnCodeFixProvider))]
[Shared]
public sealed class ThrowInFunctionalReturnCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(RuleIdentifiers.ThrowInFunctionalReturn);

    /// <summary>
    /// Every action this provider registers has a key, and a Fix All without one is refused (see
    /// <see cref="KeyedFixesOnly"/>). <c>dotnet format</c> starts Fix All from the action of whichever diagnostic it
    /// picks, not the first in source order; when this provider has none there (an Option throw, a custom error type)
    /// the key is missing and the run changes nothing.
    /// </summary>
    public override FixAllProvider GetFixAllProvider() => KeyedFixesOnly.Instance;

    public override Task RegisterCodeFixesAsync(CodeFixContext context) => RegisterAsync(context, returnNone: false);

    /// <summary>
    /// Registers the fix for the throw at the context's span: "Return None" when <paramref name="returnNone"/> is
    /// set and the return type is an Option, the Left or Fin failure when it isn't set and the type is one of those.
    /// </summary>
    internal static async Task RegisterAsync(CodeFixContext context, bool returnNone)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var semanticModel = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || semanticModel is null)
        {
            return;
        }

        var node = root.FindNode(context.Span, getInnermostNodeForTie: true);
        var throwStatement = node.FirstAncestorOrSelf<ThrowStatementSyntax>();
        var throwExpression = throwStatement is null ? node.FirstAncestorOrSelf<ThrowExpressionSyntax>() : null;
        var exceptionExpression = throwStatement?.Expression ?? throwExpression?.Expression;
        if (exceptionExpression is null)
        {
            return; // a bare rethrow has no exception value to convert
        }

        var isBranch = false;
        if (throwExpression is not null && !IsReturnedValue(throwExpression, out isBranch))
        {
            return; // e.g. "s ?? throw …" in an assignment: the surrounding expression expects the plain type
        }

        if (IsInsideTryWithCatch(exceptionExpression))
        {
            return; // the method's own catch handles this throw; a return would skip it
        }

        var thrown = (SyntaxNode?)throwStatement ?? throwExpression!;
        if (Directives.Inside(thrown) || (throwExpression is not null && Directives.After(throwExpression)))
        {
            // "throw #if X a #else b #endif": only the active branch would be converted, the other left broken.
            // "throw new X() #if Y .Tag(…) #endif": the inactive call would land on the failure, not the exception.
            // (A throw statement ends at its semicolon, so nothing behind it continues it.)
            return;
        }

        if (Directives.ConditionalInMemberAround(thrown))
        {
            return; // a catch in an inactive #if branch is invisible to IsInsideTryWithCatch
        }

        var position = exceptionExpression.SpanStart;
        var enclosing = semanticModel.GetEnclosingSymbol(position, context.CancellationToken);
        var returnType = FunctionalTypeInspector.GetEnclosingReturnType(semanticModel, position, context.CancellationToken);
        if (returnType is null)
        {
            return;
        }

        // In an async method the return statement takes the inner value; otherwise wrap it in FromResult.
        var isAsync = enclosing is IMethodSymbol { IsAsync: true };
        var valueType = returnType;
        INamedTypeSymbol? wrapper = null;
        if (FunctionalTypeInspector.TryUnwrapTaskLike(returnType, out var taskWrapper, out var inner) && inner is not null)
        {
            valueType = inner;
            wrapper = isAsync ? null : taskWrapper;
        }

        // Option<int>? and (on v4, where Either is a struct) Either<L, R>?: build the inner type's failure, which
        // converts to the nullable one. A Task wrapper keeps the nullable type, since Task<Option<int>> doesn't
        // convert to Task<Option<int>?>.
        var resultType = valueType;
        valueType = FunctionalTypeInspector.UnwrapNullable(valueType)!;

        var names = new NameWriter(semanticModel, position);
        var exception = exceptionExpression.WithoutTrivia().ToString();
        var exceptionType = semanticModel.GetTypeInfo(exceptionExpression, context.CancellationToken).Type;
        var failure = CreateFailure(valueType, exception, exceptionType, names, isBranch, returnNone, out var title, out var kind);
        if (failure is null)
        {
            return;
        }

        if (wrapper is not null)
        {
            // ValueTask.FromResult only exists on .NET 5+, so ValueTask uses its constructor, which works everywhere.
            failure = wrapper.ConstructedFrom.MetadataName == "ValueTask`1"
                ? $"new {names.Type(wrapper)}({failure})"
                : $"{names.Receiver("System.Threading.Tasks.Task")}.FromResult<{names.Type(resultType)}>({failure})";
        }

        var replacement = SyntaxFactory.ParseExpression(failure);
        var changed = Replace(context.Document, root, throwStatement, throwExpression, exceptionExpression, replacement);
        if (await CompileCheck.AddsErrorsAsync(context.Document, changed, context.CancellationToken).ConfigureAwait(false))
        {
            return;
        }

        context.RegisterCodeFix(
            CodeAction.Create(
                title: title,
                createChangedDocument: _ => Task.FromResult(changed),
                equivalenceKey: kind is null ? null : nameof(ThrowInFunctionalReturnCodeFixProvider) + "." + kind),
            context.Diagnostics);
    }

    /// <summary>
    /// True when the throw expression is the value the member returns: an expression body, a return operand,
    /// or a branch of a conditional or switch expression in one of those (through parentheses).
    /// <paramref name="isBranch"/> says it sits in a ?: or switch branch, where the failure must have the
    /// functional type itself rather than rely on target typing.
    /// </summary>
    private static bool IsReturnedValue(ThrowExpressionSyntax throwExpression, out bool isBranch)
    {
        isBranch = false;
        SyntaxNode current = throwExpression;
        while (true)
        {
            switch (current.Parent)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    current = parenthesized;
                    continue;
                case ConditionalExpressionSyntax conditional when conditional.WhenTrue == current || conditional.WhenFalse == current:
                    isBranch = true;
                    current = conditional;
                    continue;
                case SwitchExpressionArmSyntax arm when arm.Expression == current && arm.Parent is SwitchExpressionSyntax switchExpression:
                    isBranch = true;
                    current = switchExpression;
                    continue;
                case ArrowExpressionClauseSyntax:
                case ReturnStatementSyntax:
                    return true;
                case LambdaExpressionSyntax lambda:
                    return lambda.Body == current;
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// True when the throw sits in the <c>try</c> block (not a catch or finally) of a try statement with catch
    /// clauses, in the same function. Whether a catch matches the thrown type isn't worked out: any catch can
    /// change what happens, and the fix stays out.
    /// </summary>
    private static bool IsInsideTryWithCatch(SyntaxNode node)
    {
        return node.Ancestors()
            .TakeWhile(ancestor => !SyntaxShapes.IsFunctionBoundary(ancestor))
            .OfType<TryStatementSyntax>()
            .Any(tryStatement => tryStatement.Catches.Count > 0 && tryStatement.Block.Span.Contains(node.Span));
    }

    private static Document Replace(
        Document document,
        SyntaxNode root,
        ThrowStatementSyntax? throwStatement,
        ThrowExpressionSyntax? throwExpression,
        ExpressionSyntax exceptionExpression,
        ExpressionSyntax replacement)
    {
        // Comments around the exception survive: "throw /* why */ new X() /* note */;" keeps both, and so does a
        // comment on its own line between throw and the exception. When there is one, the trivia between the two is
        // kept as it was, so only the word "throw" changes.
        var throwKeyword = throwStatement?.ThrowKeyword ?? throwExpression!.ThrowKeyword;
        var between = throwKeyword.TrailingTrivia.AddRange(exceptionExpression.GetLeadingTrivia());
        var keywordComments = between.Any(SyntaxShapes.IsComment) ? between : default;
        replacement = replacement.WithTrailingTrivia(exceptionExpression.GetTrailingTrivia());

        SyntaxNode newRoot;
        if (throwStatement is not null)
        {
            // The statement keeps its own semicolon, with a comment that stands in front of it, and the new
            // keyword gets its trivia spelled out. Tokens made with SyntaxFactory.Token(kind) carry elastic trivia,
            // and a host's clean-up pass rewrites the white space around those with its own settings (the line
            // ending behind the statement, the indentation of the next one).
            var returnKeyword = SyntaxFactory.Token(
                throwStatement.GetLeadingTrivia(),
                SyntaxKind.ReturnKeyword,
                keywordComments.Count > 0 ? keywordComments : SyntaxFactory.TriviaList(SyntaxFactory.Space));
            newRoot = root.ReplaceNode(
                throwStatement,
                SyntaxFactory.ReturnStatement(default, returnKeyword, replacement, throwStatement.SemicolonToken));
        }
        else
        {
            var leading = throwExpression!.GetLeadingTrivia()
                .AddRange(keywordComments.SkipWhile(trivia => trivia.IsKind(SyntaxKind.WhitespaceTrivia)));
            newRoot = root.ReplaceNode(
                throwExpression,
                replacement.WithLeadingTrivia(leading).WithTrailingTrivia(throwExpression.GetTrailingTrivia()));
        }

        return document.WithSyntaxRoot(newRoot);
    }

    private static string? CreateFailure(
        ITypeSymbol valueType,
        string exception,
        ITypeSymbol? exceptionType,
        NameWriter names,
        bool isBranch,
        bool returnNone,
        out string title,
        out string? kind)
    {
        title = "Return a failure instead of throwing";
        kind = null;
        const string errorType = "LanguageExt.Common.Error";

        if (returnNone)
        {
            if (!FunctionalTypeInspector.IsOption(valueType))
            {
                return null;
            }

            title = "Return None instead of throwing (drops the exception)";
            return $"{names.Receiver(valueType)}.None";
        }

        if (FunctionalTypeInspector.IsEither(valueType))
        {
            var either = (INamedTypeSymbol)valueType;
            var left = either.TypeArguments[0];
            var right = either.TypeArguments[1];

            string? payload = null;
            if (FunctionalTypeInspector.IsLanguageExtError(left))
            {
                payload = $"{names.Receiver(errorType)}.New({exception})";
            }
            else if (exceptionType is not null && names.Compilation.ClassifyConversion(exceptionType, left).IsImplicit)
            {
                payload = exception;
            }

            if (payload is null)
            {
                return null;
            }

            title = "Return Left instead of throwing";
            kind = "Left";
            return $"{names.PreludeMember("Left")}<{names.Type(left)}, {names.Type(right)}>({payload})";
        }

        if (FunctionalTypeInspector.IsFin(valueType))
        {
            title = "Return a Fin failure instead of throwing";
            kind = "Fin";
            var error = $"{names.Receiver(errorType)}.New({exception})";

            // In a ?: or switch branch, a bare Error only converts to Fin through C# 9 target typing.
            return isBranch ? $"({names.Type(valueType)}){error}" : error;
        }

        return null;
    }
}
