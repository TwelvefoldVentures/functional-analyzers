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
/// <item><c>Option&lt;A&gt;</c>: <c>Option&lt;A&gt;.None</c> (the exception is dropped; the title says so).</item>
/// </list>
/// Any other shape (a custom error type, a rethrow, a throw expression that isn't the returned value, other
/// LanguageExt types) gets no fix; the diagnostic still reports.
/// Names are written in the shortest form that binds at the fix location (respecting usings and using static).
/// The fix is only offered when the edited document compiles (see <see cref="CompileCheck"/>).
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(ThrowInFunctionalReturnCodeFixProvider))]
[Shared]
public sealed class ThrowInFunctionalReturnCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(RuleIdentifiers.ThrowInFunctionalReturn);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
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

        var names = new NameWriter(semanticModel, position);
        var exception = exceptionExpression.WithoutTrivia().ToString();
        var exceptionType = semanticModel.GetTypeInfo(exceptionExpression, context.CancellationToken).Type;
        var failure = CreateFailure(valueType, exception, exceptionType, names, isBranch, out var title);
        if (failure is null)
        {
            return;
        }

        if (wrapper is not null)
        {
            // ValueTask.FromResult only exists on .NET 5+, so ValueTask uses its constructor, which works everywhere.
            failure = wrapper.ConstructedFrom.MetadataName == "ValueTask`1"
                ? $"new {names.Type(wrapper)}({failure})"
                : $"{names.Type("System.Threading.Tasks.Task")}.FromResult<{names.Type(valueType)}>({failure})";
        }

        var replacement = SyntaxFactory.ParseExpression(failure);
        var changed = Replace(context.Document, root, throwStatement, throwExpression, replacement);
        if (await CompileCheck.For(context.Document).AddsErrorsAsync(changed, context.CancellationToken).ConfigureAwait(false))
        {
            return;
        }

        context.RegisterCodeFix(
            CodeAction.Create(
                title: title,
                createChangedDocument: _ => Task.FromResult(changed),
                equivalenceKey: nameof(ThrowInFunctionalReturnCodeFixProvider)),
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

    private static Document Replace(
        Document document,
        SyntaxNode root,
        ThrowStatementSyntax? throwStatement,
        ThrowExpressionSyntax? throwExpression,
        ExpressionSyntax replacement)
    {
        SyntaxNode newRoot = throwStatement is not null
            ? root.ReplaceNode(
                throwStatement,
                SyntaxFactory.ReturnStatement(replacement)
                    .WithReturnKeyword(SyntaxFactory.Token(SyntaxKind.ReturnKeyword).WithTrailingTrivia(SyntaxFactory.Space))
                    .WithTriviaFrom(throwStatement))
            : root.ReplaceNode(throwExpression!, replacement.WithTriviaFrom(throwExpression!));

        return document.WithSyntaxRoot(newRoot);
    }

    private static string? CreateFailure(
        ITypeSymbol valueType,
        string exception,
        ITypeSymbol? exceptionType,
        NameWriter names,
        bool isBranch,
        out string title)
    {
        title = "Return a failure instead of throwing";
        const string errorType = "LanguageExt.Common.Error";

        if (FunctionalTypeInspector.IsEither(valueType))
        {
            var either = (INamedTypeSymbol)valueType;
            var left = either.TypeArguments[0];
            var right = either.TypeArguments[1];

            string? payload = null;
            if (FunctionalTypeInspector.IsLanguageExtError(left))
            {
                payload = $"{names.Type(errorType)}.New({exception})";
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
            return $"{names.PreludeMember("Left")}<{names.Type(left)}, {names.Type(right)}>({payload})";
        }

        if (FunctionalTypeInspector.IsFin(valueType))
        {
            title = "Return a Fin failure instead of throwing";
            var error = $"{names.Type(errorType)}.New({exception})";

            // In a ?: or switch branch, a bare Error only converts to Fin through C# 9 target typing.
            return isBranch ? $"({names.Type(valueType)}){error}" : error;
        }

        if (FunctionalTypeInspector.IsOption(valueType))
        {
            title = "Return None instead of throwing (drops the exception)";
            return $"{names.Type(valueType)}.None";
        }

        return null;
    }
}
