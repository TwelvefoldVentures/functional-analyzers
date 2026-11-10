using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;
using Twelvefold.FunctionalAnalyzers.Helpers;

namespace Twelvefold.FunctionalAnalyzers.CodeFixes;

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
        if (root is null)
        {
            return;
        }

        var semanticModel = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (semanticModel is null)
        {
            return;
        }

        var node = root.FindNode(context.Span);
        var throwStatement = node.FirstAncestorOrSelf<ThrowStatementSyntax>();
        var throwExpression = throwStatement is null ? node.FirstAncestorOrSelf<ThrowExpressionSyntax>() : null;

        if (throwStatement is null && throwExpression is null)
        {
            return;
        }

        var targetSpanStart = (throwStatement?.SpanStart ?? throwExpression!.SpanStart);
        var containingSymbol = semanticModel.GetEnclosingSymbol(targetSpanStart, context.CancellationToken);
        var returnType = containingSymbol switch
        {
            IMethodSymbol methodSymbol => methodSymbol.ReturnType,
            IPropertySymbol propertySymbol => propertySymbol.Type,
            _ => null
        };

        if (!FunctionalTypeInspector.ReturnsFunctionalType(returnType))
        {
            return;
        }

        context.RegisterCodeFix(
            CodeAction.Create(
                title: "Convert throw to functional failure",
                createChangedDocument: cancellationToken => ReplaceThrowAsync(context.Document, throwStatement, throwExpression, returnType!, containingSymbol!, cancellationToken),
                equivalenceKey: nameof(ThrowInFunctionalReturnCodeFixProvider)),
            context.Diagnostics);
    }

    private static async Task<Document> ReplaceThrowAsync(
        Document document,
        ThrowStatementSyntax? throwStatement,
        ThrowExpressionSyntax? throwExpression,
        ITypeSymbol returnType,
        ISymbol containingSymbol,
        CancellationToken cancellationToken)
    {
        var editor = await DocumentEditor.CreateAsync(document, cancellationToken).ConfigureAwait(false);

        if (throwStatement is not null)
        {
            return ReplaceThrowStatement(document, editor, throwStatement, returnType, containingSymbol);
        }

        if (throwExpression is not null)
        {
            return ReplaceThrowExpression(document, editor, throwExpression, returnType, containingSymbol);
        }

        return editor.GetChangedDocument();
    }

    private static Document ReplaceThrowStatement(
        Document document,
        DocumentEditor editor,
        ThrowStatementSyntax throwStatement,
        ITypeSymbol returnType,
        ISymbol containingSymbol)
    {
        var exceptionExpression = throwStatement.Expression;
        var replacementExpression = CreateFunctionalExpression(returnType, exceptionExpression, containingSymbol);
        if (replacementExpression is null)
        {
            return document;
        }

        var returnStatement = SyntaxFactory.ReturnStatement(replacementExpression)
            .WithLeadingTrivia(throwStatement.GetLeadingTrivia())
            .WithTrailingTrivia(throwStatement.GetTrailingTrivia());

        editor.ReplaceNode(throwStatement, returnStatement);
        return editor.GetChangedDocument();
    }

    private static Document ReplaceThrowExpression(
        Document document,
        DocumentEditor editor,
        ThrowExpressionSyntax throwExpression,
        ITypeSymbol returnType,
        ISymbol containingSymbol)
    {
        var exceptionExpression = throwExpression.Expression;
        var replacementExpression = CreateFunctionalExpression(returnType, exceptionExpression, containingSymbol);
        if (replacementExpression is null)
        {
            return document;
        }

        var newExpression = replacementExpression.WithTriviaFrom(throwExpression);

        editor.ReplaceNode(throwExpression, newExpression);
        return editor.GetChangedDocument();
    }

    private static InvocationExpressionSyntax? CreateFunctionalExpression(ITypeSymbol returnType, ExpressionSyntax? exceptionExpression, ISymbol containingSymbol)
    {
        var memberNameArgument = CreateMemberNameArgument(containingSymbol);

        if (FunctionalTypeInspector.TryUnwrapTaskLike(returnType, out var wrapper, out var innerType) && wrapper is not null && innerType is not null)
        {
            return CreateTaskLikeExpression(wrapper, innerType, exceptionExpression, containingSymbol);
        }

        if (FunctionalTypeInspector.IsLanguageExtEither(returnType))
        {
            return CreateEitherExpression((INamedTypeSymbol)returnType, exceptionExpression, memberNameArgument);
        }

        if (FunctionalTypeInspector.IsLanguageExtEitherAsync(returnType))
        {
            return CreateEitherAsyncExpression((INamedTypeSymbol)returnType, exceptionExpression, memberNameArgument);
        }

        if (FunctionalTypeInspector.IsLanguageExtOption(returnType) || FunctionalTypeInspector.IsLanguageExtOptionAsync(returnType))
        {
            return CreateOptionExpression((INamedTypeSymbol)returnType, exceptionExpression, memberNameArgument, FunctionalTypeInspector.IsLanguageExtOptionAsync(returnType));
        }

        if (FunctionalTypeInspector.IsLanguageExtTryAsync(returnType))
        {
            return CreateTryAsyncExpression((INamedTypeSymbol)returnType, exceptionExpression);
        }

        return null;
    }

    private static ArgumentSyntax CreateMemberNameArgument(ISymbol containingSymbol) =>
        SyntaxFactory.Argument(
            SyntaxFactory.LiteralExpression(
                SyntaxKind.StringLiteralExpression,
                SyntaxFactory.Literal(containingSymbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat))));

    private static InvocationExpressionSyntax? CreateTaskLikeExpression(
        INamedTypeSymbol wrapper,
        ITypeSymbol innerType,
        ExpressionSyntax? exceptionExpression,
        ISymbol containingSymbol)
    {
        var innerExpression = CreateFunctionalExpression(innerType, exceptionExpression, containingSymbol);
        if (innerExpression is null)
        {
            return null;
        }

        var innerTypeDisplay = innerType.ToDisplayString(FunctionalTypeInspector.FullyQualifiedFormat);
        var wrapperDisplay = wrapper.ConstructedFrom.ToDisplayString(new SymbolDisplayFormat(
            globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
            genericsOptions: SymbolDisplayGenericsOptions.None,
            miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes));

        var fromResultCall = wrapperDisplay switch
        {
            "global::System.Threading.Tasks.Task" => $"global::System.Threading.Tasks.Task.FromResult<{innerTypeDisplay}>",
            "global::System.Threading.Tasks.ValueTask" => $"global::System.Threading.Tasks.ValueTask.FromResult<{innerTypeDisplay}>",
            _ => null
        };

        return fromResultCall is null
            ? null
            : SyntaxFactory.InvocationExpression(
                SyntaxFactory.ParseExpression(fromResultCall),
                SyntaxFactory.ArgumentList(
                    SyntaxFactory.SingletonSeparatedList(
                        SyntaxFactory.Argument(innerExpression))));
    }

    private static InvocationExpressionSyntax CreateEitherExpression(
        INamedTypeSymbol returnType,
        ExpressionSyntax? exceptionExpression,
        ArgumentSyntax memberNameArgument)
    {
        var leftType = returnType.TypeArguments[0].ToDisplayString(FunctionalTypeInspector.FullyQualifiedFormat);
        var rightType = returnType.TypeArguments[1].ToDisplayString(FunctionalTypeInspector.FullyQualifiedFormat);
        var errorExpression = CreateErrorExpression(exceptionExpression);

        return SyntaxFactory.InvocationExpression(
            SyntaxFactory.ParseExpression($"global::Twelvefold.Core.Functional.FunctionalGuardrails.LogLeft<{leftType}, {rightType}>"),
            SyntaxFactory.ArgumentList(
                SyntaxFactory.SeparatedList(new[]
                {
                    SyntaxFactory.Argument(errorExpression),
                    memberNameArgument
                })));
    }

    private static InvocationExpressionSyntax CreateEitherAsyncExpression(
        INamedTypeSymbol returnType,
        ExpressionSyntax? exceptionExpression,
        ArgumentSyntax memberNameArgument)
    {
        var leftType = returnType.TypeArguments[0].ToDisplayString(FunctionalTypeInspector.FullyQualifiedFormat);
        var rightType = returnType.TypeArguments[1].ToDisplayString(FunctionalTypeInspector.FullyQualifiedFormat);
        var errorExpression = CreateErrorExpression(exceptionExpression);

        return SyntaxFactory.InvocationExpression(
            SyntaxFactory.ParseExpression($"global::Twelvefold.Core.Functional.FunctionalGuardrails.LogLeftAsync<{leftType}, {rightType}>"),
            SyntaxFactory.ArgumentList(
                SyntaxFactory.SeparatedList(new[]
                {
                    SyntaxFactory.Argument(errorExpression),
                    memberNameArgument
                })));
    }

    private static InvocationExpressionSyntax CreateOptionExpression(
        INamedTypeSymbol returnType,
        ExpressionSyntax? exceptionExpression,
        ArgumentSyntax memberNameArgument,
        bool isAsync)
    {
        var valueType = returnType.TypeArguments[0].ToDisplayString(FunctionalTypeInspector.FullyQualifiedFormat);
        var exceptionArg = SyntaxFactory.Argument(CreateExceptionExpression(exceptionExpression));
        var args = SyntaxFactory.ArgumentList(
            SyntaxFactory.SeparatedList(new[]
            {
                exceptionArg,
                memberNameArgument
            }));

        var invocationTarget = isAsync
            ? $"global::Twelvefold.Core.Functional.FunctionalGuardrails.LogNoneAsync<{valueType}>"
            : $"global::Twelvefold.Core.Functional.FunctionalGuardrails.LogNone<{valueType}>";

        return SyntaxFactory.InvocationExpression(
            SyntaxFactory.ParseExpression(invocationTarget),
            args);
    }

    private static InvocationExpressionSyntax CreateTryAsyncExpression(
        INamedTypeSymbol returnType,
        ExpressionSyntax? exceptionExpression)
    {
        var valueType = returnType.TypeArguments[0].ToDisplayString(FunctionalTypeInspector.FullyQualifiedFormat);
        var exception = CreateExceptionExpression(exceptionExpression);

        return SyntaxFactory.InvocationExpression(
            SyntaxFactory.ParseExpression($"global::LanguageExt.Prelude.TryAsync<{valueType}>"),
            SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(
                SyntaxFactory.Argument(
                    SyntaxFactory.ParenthesizedLambdaExpression()
                        .WithAsyncKeyword(SyntaxFactory.Token(SyntaxKind.AsyncKeyword))
                        .WithExpressionBody(
                            SyntaxFactory.AwaitExpression(
                                SyntaxFactory.InvocationExpression(
                                    SyntaxFactory.ParseExpression($"global::System.Threading.Tasks.Task.FromException<{valueType}>"),
                                    SyntaxFactory.ArgumentList(
                                        SyntaxFactory.SingletonSeparatedList(
                                            SyntaxFactory.Argument(exception))))))))));
    }

    private static ExpressionSyntax CreateExceptionExpression(ExpressionSyntax? exceptionExpression) =>
        exceptionExpression?.WithoutTrivia() ?? SyntaxFactory.ObjectCreationExpression(
            SyntaxFactory.ParseTypeName("global::System.Exception"),
            SyntaxFactory.ArgumentList(),
            initializer: null);

    private static InvocationExpressionSyntax CreateErrorExpression(ExpressionSyntax? exceptionExpression)
    {
        return exceptionExpression is null
            ? SyntaxFactory.InvocationExpression(
                SyntaxFactory.ParseExpression("global::Twelvefold.Core.Functional.ApplicationError.Internal"),
                SyntaxFactory.ArgumentList(
                    SyntaxFactory.SingletonSeparatedList(
                        SyntaxFactory.Argument(SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal("TODO: map original exception"))))))
            : SyntaxFactory.InvocationExpression(
                SyntaxFactory.ParseExpression("global::Twelvefold.Core.Functional.ApplicationError.FromException"),
                SyntaxFactory.ArgumentList(
                    SyntaxFactory.SingletonSeparatedList(
                        SyntaxFactory.Argument(exceptionExpression.WithoutTrivia()))));
    }
}
