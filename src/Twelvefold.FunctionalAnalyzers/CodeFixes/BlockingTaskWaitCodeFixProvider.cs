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
/// Rewrites <c>task.Result</c>, <c>task.Wait()</c> and <c>task.GetAwaiter().GetResult()</c> to <c>await task</c>,
/// parenthesized when the result is used as a receiver. <c>Wait(timeout)</c> gets no fix.
/// Offered only inside an async method, local function or lambda: making a synchronous member async
/// changes its signature and every caller, which is not a safe automatic fix. Also not offered where the
/// compiler rejects the await (see <see cref="CompileCheck"/>).
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(BlockingTaskWaitCodeFixProvider))]
[Shared]
public sealed class BlockingTaskWaitCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(RuleIdentifiers.BlockingTaskWait);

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
        if (node is ExpressionStatementSyntax statement)
        {
            node = statement.Expression;
        }

        if (!TryGetBlockingCall(node, out var blockingCall, out var taskExpression))
        {
            return;
        }

        if (StartsWithBinding(taskExpression))
        {
            return; // holder?.Task.Result: "await .Task" doesn't parse, and awaiting the whole access changes null handling
        }

        if (semanticModel.GetEnclosingSymbol(blockingCall.SpanStart, context.CancellationToken) is not IMethodSymbol { IsAsync: true })
        {
            return;
        }

        if (UsesReferences(blockingCall, semanticModel, context.CancellationToken))
        {
            return; // a Span, ref local or ref return live across the new await only fails at emit (see CompileCheck)
        }

        var awaitExpression = SyntaxFactory.ParseExpression($"await {taskExpression.WithoutTrivia()}");
        if (NeedsParentheses(blockingCall))
        {
            awaitExpression = SyntaxFactory.ParenthesizedExpression(awaitExpression);
        }

        var changed = context.Document.WithSyntaxRoot(root.ReplaceNode(blockingCall, awaitExpression.WithTriviaFrom(blockingCall)));

        // C# forbids await in a lock body, a catch filter, an unsafe context and later query clauses, among others.
        if (await CompileCheck.AddsErrorsAsync(context.Document, changed, context.CancellationToken).ConfigureAwait(false))
        {
            return;
        }

        context.RegisterCodeFix(
            CodeAction.Create(
                title: "Await instead of blocking",
                createChangedDocument: _ => Task.FromResult(changed),
                equivalenceKey: nameof(BlockingTaskWaitCodeFixProvider)),
            context.Diagnostics);
    }

    /// <summary>
    /// await binds looser than member access, invocation and indexing, so "task.Result.IsRight" must become
    /// "(await task).IsRight", not "await task.IsRight".
    /// </summary>
    private static bool NeedsParentheses(ExpressionSyntax blockingCall) =>
        blockingCall.Parent switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.Expression == blockingCall,
            ConditionalAccessExpressionSyntax conditionalAccess => conditionalAccess.Expression == blockingCall,
            ElementAccessExpressionSyntax elementAccess => elementAccess.Expression == blockingCall,
            InvocationExpressionSyntax invocation => invocation.Expression == blockingCall,
            PostfixUnaryExpressionSyntax => true,
            _ => false,
        };

    /// <summary>
    /// True when the function around <paramref name="node"/> holds anything by reference: a ref struct (Span and
    /// the like, including a foreach enumerator the compiler creates), a <c>ref</c> or <c>ref readonly</c> local,
    /// or a call, property or indexer that returns by ref. Top-level statements count as one function.
    /// None of these can be kept across an await (CS4007, CS9217, CS8178), and the compiler only reports that
    /// while emitting, which <see cref="CompileCheck"/> can't see. Rather than work out what is live across the
    /// new await, the fix stays out of any function that uses one.
    /// </summary>
    private static bool UsesReferences(SyntaxNode node, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        var function = node.Ancestors().FirstOrDefault(ancestor => ancestor
            is AnonymousFunctionExpressionSyntax
            or LocalFunctionStatementSyntax
            or BaseMethodDeclarationSyntax
            or AccessorDeclarationSyntax
            or CompilationUnitSyntax); // top-level statements: scan the whole file

        // A nested lambda or local function (or, for top-level code, a type declared in the file) is its own
        // function: nothing by-ref inside it can be live across an await out here.
        return function is not null && function.DescendantNodes(child => child == function || child
            is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or BaseTypeDeclarationSyntax))
            .Any(descendant =>
        {
            if (descendant is CommonForEachStatementSyntax forEach)
            {
                // foreach over a type whose GetEnumerator returns a ref struct keeps that enumerator alive.
                return semanticModel.GetForEachStatementInfo(forEach).GetEnumeratorMethod?.ReturnType.IsRefLikeType == true;
            }

            if (descendant is not ExpressionSyntax expression)
            {
                return false;
            }

            if (expression is RefTypeSyntax)
            {
                return true; // ref var x = ref …, ref readonly var x = …, foreach (ref var x in …)
            }

            var typeInfo = semanticModel.GetTypeInfo(expression, cancellationToken);
            if (typeInfo.Type?.IsRefLikeType == true || typeInfo.ConvertedType?.IsRefLikeType == true)
            {
                return true;
            }

            return semanticModel.GetSymbolInfo(expression, cancellationToken).Symbol switch
            {
                IMethodSymbol method => method.ReturnsByRef || method.ReturnsByRefReadonly,
                IPropertySymbol property => property.ReturnsByRef || property.ReturnsByRefReadonly,
                _ => false,
            };
        });
    }

    /// <summary>True when the expression's leftmost part is a ?. member or element binding (looking through ! and parentheses).</summary>
    private static bool StartsWithBinding(ExpressionSyntax expression)
    {
        while (true)
        {
            switch (expression)
            {
                case MemberBindingExpressionSyntax:
                case ElementBindingExpressionSyntax:
                    return true;
                case MemberAccessExpressionSyntax memberAccess:
                    expression = memberAccess.Expression;
                    continue;
                case InvocationExpressionSyntax invocation:
                    expression = invocation.Expression;
                    continue;
                case ElementAccessExpressionSyntax elementAccess:
                    expression = elementAccess.Expression;
                    continue;
                case PostfixUnaryExpressionSyntax postfix:
                    expression = postfix.Operand;
                    continue;
                case ParenthesizedExpressionSyntax parenthesized:
                    expression = parenthesized.Expression;
                    continue;
                default:
                    return false;
            }
        }
    }

    private static bool TryGetBlockingCall(SyntaxNode node, out ExpressionSyntax blockingCall, out ExpressionSyntax taskExpression)
    {
        switch (node)
        {
            // task.Result
            case MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Result" } result:
                blockingCall = result;
                taskExpression = result.Expression;
                return true;

            // task.Wait(). Wait(timeout) returns bool and has no await equivalent, so it gets no fix.
            case InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Wait" } wait,
                ArgumentList.Arguments.Count: 0,
            } waitCall:
                blockingCall = waitCall;
                taskExpression = wait.Expression;
                return true;

            // task.GetAwaiter().GetResult()
            case InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax
                {
                    Name.Identifier.ValueText: "GetResult",
                    Expression: InvocationExpressionSyntax
                    {
                        Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetAwaiter" } getAwaiter,
                    },
                },
            } getResultCall:
                blockingCall = getResultCall;
                taskExpression = getAwaiter.Expression;
                return true;

            default:
                blockingCall = null!;
                taskExpression = null!;
                return false;
        }
    }
}
