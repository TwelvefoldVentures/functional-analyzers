using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Twelvefold.FunctionalAnalyzers.Helpers;

namespace Twelvefold.FunctionalAnalyzers.CodeFixes;

/// <summary>
/// Rewrites <c>task.Result</c>, <c>task.Wait()</c> and <c>task.GetAwaiter().GetResult()</c> to <c>await task</c>,
/// parenthesized when the result is used as a receiver. <c>Wait(timeout)</c> gets no fix. The task is kept as
/// written, with its comments; only the blocking member goes.
/// Offered only inside an async method, local function or lambda: making a synchronous member async
/// changes its signature and every caller, which is not a safe automatic fix. Also not offered where the
/// compiler rejects the await (see <see cref="CompileCheck"/>), or where the await compiles but behaves
/// differently:
/// <list type="bullet">
/// <item>an async function that returns <c>void</c> (an async lambda passed as an <c>Action</c>, an
/// <c>async void</c> method): while it blocks, it finishes before its caller goes on; with an await it returns
/// at the await and nothing can wait for the rest. The same for an async lambda passed to a call that hands
/// back a <c>Task&lt;Task&gt;</c> (<c>Task.Factory.StartNew</c>, <c>ContinueWith</c>), which drops the lambda's
/// own task;</item>
/// <item>a catch in the same function that looks at <c>AggregateException</c> (which <c>.Result</c> and
/// <c>.Wait()</c> throw and <c>await</c> doesn't);</item>
/// <item>a member that takes, releases or asks about a lock that belongs to the thread that took it, that opens
/// a scope bound to its thread (a <c>TransactionScope</c> that doesn't flow, <c>ExecutionContext.SuppressFlow</c>),
/// or that uses per-thread state (a <c>[ThreadStatic]</c> field, <c>ThreadLocal&lt;T&gt;.Value</c>, a
/// <c>Thread</c> data slot): the code after an await can run on another thread;</item>
/// <item>a blocking call with a preprocessor directive inside it or directly behind it, and a member with
/// conditional compilation anywhere in it (see <see cref="Directives"/>).</item>
/// </list>
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(BlockingTaskWaitCodeFixProvider))]
[Shared]
public sealed class BlockingTaskWaitCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(RuleIdentifiers.BlockingTaskWait);

    private static readonly FixAllProvider FixAll = new OneKindFixAll(nameof(BlockingTaskWaitCodeFixProvider));

    /// <summary>The batch fixer; a request without an equivalence key gets this provider's one kind of fix
    /// (see <see cref="OneKindFixAll"/>).</summary>
    public override FixAllProvider GetFixAllProvider() => FixAll;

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

        if (!TryGetBlockingCall(node, out var blockingCall, out var taskExpression, out var throwsAggregate))
        {
            return;
        }

        if (blockingCall.Parent is LambdaExpressionSyntax { ExpressionBody: { } lambdaBody }
            && lambdaBody == blockingCall
            && taskExpression.Parent is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Wait" })
        {
            // "async () => task.Wait()" has no value and is a Func<Task>. "async () => await task" has one and is a
            // Func<Task<T>>: another overload can bind, and a var gets another type.
            return;
        }

        if (StartsWithBinding(taskExpression))
        {
            return; // holder?.Task.Result: "await .Task" doesn't parse, and awaiting the whole access changes null handling
        }

        if (Directives.Inside(blockingCall) || Directives.After(blockingCall))
        {
            return; // "task #if X .WaitAsync(…) #endif .Result": the edit would drop or split another configuration's code
        }

        if (Directives.ConditionalInMemberAround(blockingCall))
        {
            return; // a catch or a lock in an inactive #if branch is invisible to the checks below
        }

        // Not an async function that returns void. While it blocks, such a function finishes before its caller
        // goes on (List.ForEach(async x => … .Result …) sees every result); with an await it returns at the await,
        // and nothing can wait for the rest.
        // Top-level statements have no async keyword to add: the program becomes async with its first await.
        if (!IsDirectlyInTopLevelStatements(blockingCall)
            && semanticModel.GetEnclosingSymbol(blockingCall.SpanStart, context.CancellationToken) is not IMethodSymbol { IsAsync: true, ReturnsVoid: false })
        {
            return;
        }

        if (CalleeDropsTheTask(blockingCall, semanticModel, context.CancellationToken))
        {
            return; // await Task.Factory.StartNew(async () => … .Result …) waits for the outer task only
        }

        if (UsesReferences(FunctionNodes(blockingCall), semanticModel, context.CancellationToken))
        {
            return; // a Span, ref local or ref return live across the new await only fails at emit (see CompileCheck)
        }

        var memberNodes = MemberNodes(blockingCall);
        if (UsesThreadAffineLock(memberNodes, semanticModel, context.CancellationToken))
        {
            return; // Monitor.Exit after the await can run on another thread and throw SynchronizationLockException
        }

        if (UsesThreadLocalState(memberNodes, semanticModel, context.CancellationToken))
        {
            return; // "_depth++; … await …; _depth--;" would count on two threads, each with its own copy
        }

        // Only Task wraps: ValueTask<T>.Result throws the task's own exception, the same one await throws. (On a
        // ValueTask backed by a source that hasn't finished, Result doesn't block at all and usually throws
        // InvalidOperationException; await waits. That misuse changes with or without a catch, so no catch test
        // can guard it. TFP003.md says so.)
        if (throwsAggregate
            && !IsValueTask(semanticModel.GetTypeInfo(taskExpression, context.CancellationToken).Type)
            && CatchSeesDifferentException(blockingCall, semanticModel, context.CancellationToken))
        {
            return; // .Result throws AggregateException, await throws the inner exception: a catch can match differently
        }

        var changed = context.Document.WithSyntaxRoot(root.ReplaceNode(blockingCall, Await(blockingCall, taskExpression)));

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
    /// <c>await</c> in front of the task node itself, not of its text parsed again, so the task stays as written:
    /// its line breaks and the comments inside it. The blocking member's own tokens go. A comment between the task
    /// and the end of that member ("task /* why */ .Result") stays behind the task with the trivia around it; with
    /// no comment there, the white space and line breaks go with the member.
    /// </summary>
    private static ExpressionSyntax Await(ExpressionSyntax blockingCall, ExpressionSyntax taskExpression)
    {
        var memberTokens = blockingCall.DescendantTokens().Where(token => token.SpanStart >= taskExpression.Span.End).ToList();
        var between = taskExpression.GetTrailingTrivia();
        for (var i = 0; i < memberTokens.Count; i++)
        {
            between = between.AddRange(memberTokens[i].LeadingTrivia);
            if (i < memberTokens.Count - 1)
            {
                between = between.AddRange(memberTokens[i].TrailingTrivia); // the last token's is the call's own
            }
        }

        var kept = between.Any(IsComment) ? WithoutSpaceAtEndOfLine(between) : SyntaxFactory.TriviaList();
        var after = blockingCall.GetTrailingTrivia();
        var parenthesize = NeedsParentheses(blockingCall);

        // Every new token gets its trivia spelled out. A token made with SyntaxFactory.Token(kind) carries elastic
        // trivia, and a host's clean-up pass rewrites the white space around those with its own settings: the
        // line ending behind "(await task)" and the indentation of the line after it.
        var none = SyntaxFactory.TriviaList();
        ExpressionSyntax awaitExpression = SyntaxFactory.AwaitExpression(
            SyntaxFactory.Token(parenthesize ? none : blockingCall.GetLeadingTrivia(), SyntaxKind.AwaitKeyword, SyntaxFactory.TriviaList(SyntaxFactory.Space)),
            taskExpression.WithoutLeadingTrivia().WithTrailingTrivia(parenthesize ? kept : kept.AddRange(after)));
        if (parenthesize)
        {
            awaitExpression = SyntaxFactory.ParenthesizedExpression(
                SyntaxFactory.Token(blockingCall.GetLeadingTrivia(), SyntaxKind.OpenParenToken, none),
                awaitExpression,
                SyntaxFactory.Token(none, SyntaxKind.CloseParenToken, after));
        }

        return awaitExpression;
    }

    /// <summary>A comment of any kind. "///" and "/** */" are documentation-comment trivia when the parser reads
    /// doc comments, wherever they stand.</summary>
    private static bool IsComment(SyntaxTrivia trivia) =>
        trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
        || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
        || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
        || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

    /// <summary>True when no lambda or local function stands between the call and the top-level statements.</summary>
    private static bool IsDirectlyInTopLevelStatements(SyntaxNode blockingCall) =>
        blockingCall.Ancestors().FirstOrDefault(ancestor => ancestor
            is AnonymousFunctionExpressionSyntax
            or LocalFunctionStatementSyntax
            or MemberDeclarationSyntax) is GlobalStatementSyntax;

    /// <summary>
    /// Drops the white space at the end of the list when it follows a comment on the same line
    /// ("task /* why */ .Result" becomes "await task /* why */"). After a line break it is the indentation of
    /// what comes next, and stays.
    /// </summary>
    private static SyntaxTriviaList WithoutSpaceAtEndOfLine(SyntaxTriviaList trivia)
    {
        var end = trivia.Count;
        while (end > 0 && trivia[end - 1].IsKind(SyntaxKind.WhitespaceTrivia))
        {
            end--;
        }

        return end > 0 && trivia[end - 1].IsKind(SyntaxKind.EndOfLineTrivia) ? trivia : SyntaxFactory.TriviaList(trivia.Take(end));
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
    /// True when the blocking call sits in an async lambda or anonymous method that is passed to a call whose
    /// result is a <c>Task&lt;Task&gt;</c> or <c>Task&lt;Task&lt;T&gt;&gt;</c>: <c>Task.Factory.StartNew(async …)</c>,
    /// <c>task.ContinueWith(async …)</c>, <c>new Task&lt;Task&gt;(async …)</c>. The callee can't await the lambda's
    /// task; it wraps it. Awaiting the outer task waits until the lambda returns, which while it blocks is when
    /// it has finished, and with an await is at that await. The fix stays where the inner task is handed on
    /// (see <see cref="InnerTaskIsHandedOn"/>). A lambda whose task goes anywhere else
    /// (<c>items.Select(async …)</c>) isn't judged: it looks the same whether the tasks are awaited later or not.
    /// </summary>
    private static bool CalleeDropsTheTask(SyntaxNode blockingCall, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        var function = blockingCall.Ancestors().FirstOrDefault(ancestor => ancestor
            is AnonymousFunctionExpressionSyntax
            or LocalFunctionStatementSyntax
            or MemberDeclarationSyntax);
        if (function is not AnonymousFunctionExpressionSyntax)
        {
            return false;
        }

        var operation = semanticModel.GetOperation(function, cancellationToken);
        // Up to the argument the lambda ends up in: through the delegate it becomes, and through a conditional,
        // a coalesce or a switch expression that picks it ("StartNew(fast ? async () => … : async () => …)").
        while (operation
            is IAnonymousFunctionOperation
            or IDelegateCreationOperation
            or IConversionOperation
            or IParenthesizedOperation
            or IConditionalOperation
            or ICoalesceOperation
            or ISwitchExpressionArmOperation
            or ISwitchExpressionOperation)
        {
            operation = operation.Parent;
        }

        if (operation is not IArgumentOperation { Parent: (IInvocationOperation or IObjectCreationOperation) and var call }
            || call.Type is not INamedTypeSymbol { TypeArguments.Length: 1 } outer
            || !IsTask(outer)
            || !IsTask(outer.TypeArguments[0]))
        {
            return false;
        }

        return !InnerTaskIsHandedOn(call);
    }

    /// <summary>
    /// True when the <c>Task&lt;Task&gt;</c> goes straight into <c>TaskExtensions.Unwrap</c> (as an extension
    /// call or a static one) or is awaited twice (<c>await await Task.Factory.StartNew(async …)</c>): both wait
    /// for the lambda's own task. Another method that happens to be called Unwrap says nothing about that.
    /// </summary>
    private static bool InnerTaskIsHandedOn(IOperation call)
    {
        var user = UserOf(call);
        if (user is IArgumentOperation { Parent: IInvocationOperation { TargetMethod: { Name: "Unwrap" } method } })
        {
            return method.ContainingType?.ToDisplayString() == "System.Threading.Tasks.TaskExtensions";
        }

        return user is IAwaitOperation && UserOf(user) is IAwaitOperation;
    }

    /// <summary>The operation that uses <paramref name="operation"/>'s value, past parentheses and conversions.</summary>
    private static IOperation? UserOf(IOperation operation)
    {
        var parent = operation.Parent;
        while (parent is IParenthesizedOperation or IConversionOperation)
        {
            parent = parent.Parent;
        }

        return parent;
    }

    /// <summary>Task, Task&lt;T&gt;, ValueTask or ValueTask&lt;T&gt;.</summary>
    private static bool IsTask(ITypeSymbol type) =>
        type is INamedTypeSymbol { Name: "Task" or "ValueTask" } named
        && named.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks";

    /// <summary>
    /// True when the function (see <see cref="FunctionNodes"/>) holds anything by reference: a ref struct (Span and
    /// the like, including a foreach enumerator the compiler creates), a local of a type parameter that
    /// <c>allows ref struct</c>, a <c>ref</c> or <c>ref readonly</c> local, a ref conditional, an element of an
    /// inline array (the compiler reads it through a reference), or a call, property or indexer that returns by ref.
    /// None of these can be kept across an await (CS4007, CS9217, CS8178), and the compiler only reports that
    /// while emitting, which <see cref="CompileCheck"/> can't see. Rather than work out what is live across the
    /// new await, the fix stays out of any function that uses one.
    /// </summary>
    private static bool UsesReferences(IReadOnlyList<SyntaxNode> functionNodes, SemanticModel semanticModel, CancellationToken cancellationToken) =>
        functionNodes.Any(descendant =>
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

            if (expression is RefTypeSyntax or RefExpressionSyntax)
            {
                // ref var x = ref …, ref readonly var x = …, foreach (ref var x in …), and a ref conditional
                // "c ? ref a : ref b": an await in the same expression is CS8325, also reported only at emit.
                return true;
            }

            var typeInfo = semanticModel.GetTypeInfo(expression, cancellationToken);
            if (MayBeRefStruct(typeInfo.Type) || MayBeRefStruct(typeInfo.ConvertedType))
            {
                return true;
            }

            if (expression is ElementAccessExpressionSyntax elementAccess
                && IsInlineArray(semanticModel.GetTypeInfo(elementAccess.Expression, cancellationToken).Type))
            {
                return true; // "counters[1] += await …" is CS8178: the element is a reference into the struct
            }

            return semanticModel.GetSymbolInfo(expression, cancellationToken).Symbol switch
            {
                IMethodSymbol method => method.ReturnsByRef || method.ReturnsByRefReadonly,
                IPropertySymbol property => property.ReturnsByRef || property.ReturnsByRefReadonly,
                _ => false,
            };
        });

    private static bool MayBeRefStruct(ITypeSymbol? type) =>
        type is { IsRefLikeType: true } or ITypeParameterSymbol { AllowsRefLikeType: true };

    private static bool IsInlineArray(ITypeSymbol? type) =>
        type?.GetAttributes().Any(attribute =>
            attribute.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.InlineArrayAttribute") == true;

    /// <summary>
    /// The nodes of the function around <paramref name="node"/>. Top-level statements count as one function, the
    /// whole file. A nested lambda or local function (or, for top-level code, a type declared in the file) is its
    /// own function and is left out: nothing inside it is live across an await out here.
    /// </summary>
    private static IReadOnlyList<SyntaxNode> FunctionNodes(SyntaxNode node)
    {
        var function = node.Ancestors().FirstOrDefault(ancestor => ancestor
            is AnonymousFunctionExpressionSyntax
            or LocalFunctionStatementSyntax
            or BaseMethodDeclarationSyntax
            or AccessorDeclarationSyntax
            or CompilationUnitSyntax);

        return function is null
            ? Array.Empty<SyntaxNode>()
            : function.DescendantNodes(child => child == function || child
                is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or BaseTypeDeclarationSyntax))
                .ToList();
    }

    /// <summary>
    /// The nodes of the whole member around <paramref name="node"/>: the method, constructor, property or field
    /// declaration, with every lambda and local function in it. Top-level statements count as one member, the file
    /// without the types declared in it.
    /// <para>
    /// The thread checks read all of it, not just the function that holds the blocking call. A lock taken in a
    /// local function ("void Acquire() => Monitor.Enter(gate);") is taken by the member that calls it, and which
    /// function calls which isn't worked out: these APIs are rare, so staying out of a few safe members costs
    /// little. Other members (callees) aren't read.
    /// </para>
    /// </summary>
    private static IReadOnlyList<SyntaxNode> MemberNodes(SyntaxNode node)
    {
        var member = node.Ancestors().FirstOrDefault(ancestor => ancestor
            is CompilationUnitSyntax
            or (MemberDeclarationSyntax and not GlobalStatementSyntax));

        return member is null
            ? Array.Empty<SyntaxNode>()
            : member.DescendantNodes(child => child == member || child is not BaseTypeDeclarationSyntax).ToList();
    }

    /// <summary>
    /// True when the member takes, releases or asks about a lock that belongs to a thread: a <c>lock</c> statement,
    /// Monitor, Mutex (WaitOne, also through a WaitHandle, WaitAll or WaitAny, a Mutex created already owned,
    /// ReleaseMutex), ReaderWriterLock, ReaderWriterLockSlim, SpinLock and System.Threading.Lock. A release counts
    /// on its own, and so does a question ("Monitor.IsEntered(gate)", "rwLock.IsWriteLockHeld"): the lock may have
    /// been taken by a caller or by a method this one calls, and it is held across the blocking call either way.
    /// A lock method used as a method group counts too ("Action enter = rwLock.EnterWriteLock;").
    /// <para>
    /// The compiler rejects an await written inside a <c>lock</c> body, but not one in a local function or lambda
    /// that runs under the lock, and none of the hand-written forms: those compile and then fail or hang at run time.
    /// </para>
    /// <para>
    /// Two scopes are bound to their thread the same way and count here too: a <c>TransactionScope</c> created
    /// without <c>TransactionScopeAsyncFlowOption.Enabled</c>, and <c>ExecutionContext.SuppressFlow()</c>. Both
    /// throw InvalidOperationException when disposed on another thread. Ending a suppressed flow counts on its
    /// own, like a lock release (<c>ExecutionContext.RestoreFlow()</c>, <c>Undo()</c> or <c>Dispose()</c> on the
    /// <c>AsyncFlowControl</c>): a caller may have suppressed it.
    /// </para>
    /// </summary>
    private static bool UsesThreadAffineLock(IReadOnlyList<SyntaxNode> memberNodes, SemanticModel semanticModel, CancellationToken cancellationToken) =>
        memberNodes.Any(node => node switch
        {
            LockStatementSyntax => true,
            InvocationExpressionSyntax =>
                semanticModel.GetOperation(node, cancellationToken) is IInvocationOperation call
                && IsLockMethod(call.TargetMethod, call.Instance?.Type, call.Arguments),
            BaseObjectCreationExpressionSyntax =>
                semanticModel.GetOperation(node, cancellationToken) is IObjectCreationOperation { Constructor: { } constructor, Arguments: var arguments }
                && (IsMutex(constructor.ContainingType)
                    ? OwnsMutexFromTheStart(arguments)
                    : IsTransactionScopeBoundToItsThread(constructor.ContainingType, arguments)),
            MemberAccessExpressionSyntax or MemberBindingExpressionSyntax or SimpleNameSyntax =>
                semanticModel.GetOperation(node, cancellationToken) switch
                {
                    IMethodReferenceOperation reference => IsLockMethod(reference.Method, reference.Instance?.Type, arguments: default),
                    IPropertyReferenceOperation reference => AsksWhetherLockIsHeld(reference.Property),
                    _ => false,
                },
            _ => false,
        });

    /// <param name="arguments">The call's arguments; default for a method group, which has none yet.</param>
    private static bool IsLockMethod(IMethodSymbol method, ITypeSymbol? receiver, ImmutableArray<IArgumentOperation> arguments)
    {
        var name = method.Name;
        switch (method.ContainingType?.ToDisplayString())
        {
            case "System.Threading.Monitor":
                // Wait, Pulse and PulseAll don't take the lock, but they throw SynchronizationLockException
                // unless this thread holds it, so a member that calls one holds the lock as surely as one that
                // calls Exit. IsEntered asks about this thread: after an await the answer is about another one.
                return name is "Enter" or "TryEnter" or "Exit" or "Wait" or "Pulse" or "PulseAll" or "IsEntered";
            case "System.Threading.SpinLock":
                return name is "Enter" or "TryEnter" or "Exit";
            case "System.Threading.Lock":
                return name is "Enter" or "TryEnter" or "EnterScope" or "Exit";
            case "System.Threading.ReaderWriterLockSlim":
                return name.StartsWith("Enter", StringComparison.Ordinal)
                    || name.StartsWith("TryEnter", StringComparison.Ordinal)
                    || name.StartsWith("Exit", StringComparison.Ordinal);
            case "System.Threading.ReaderWriterLock":
                return name.StartsWith("Acquire", StringComparison.Ordinal)
                    || name.StartsWith("Release", StringComparison.Ordinal)
                    || name is "UpgradeToWriterLock" or "DowngradeFromWriterLock" or "RestoreLock";
            case "System.Threading.WaitHandle":
                // Only a Mutex is owned by a thread. WaitOne is declared on WaitHandle, so the receiver's static
                // type decides: a Mutex, or a plain WaitHandle that may hold one. The operation's instance is the
                // receiver however the call is written ("m.WaitOne()", "m?.WaitOne()", "m!.WaitOne()"). WaitAll,
                // WaitAny and SignalAndWait can acquire a Mutex among their handles.
                return name is "WaitAll" or "WaitAny" or "SignalAndWait"
                    || (name == "WaitOne" && MayBeMutex(receiver));
            case "System.Threading.Mutex":
                return name == "ReleaseMutex";
            case "System.Threading.MutexAcl":
                return name == "Create" && (arguments.IsDefault || OwnsMutexFromTheStart(arguments));
            case "System.Threading.ExecutionContext":
                // The AsyncFlowControl that SuppressFlow returns must be undone on the thread that suppressed the
                // flow, and RestoreFlow throws on a thread whose flow isn't suppressed.
                return name is "SuppressFlow" or "RestoreFlow";
            case "System.Threading.AsyncFlowControl":
                return name is "Undo" or "Dispose";
            default:
                return false;
        }
    }

    /// <summary>The properties that say whether the current thread holds a lock.</summary>
    private static bool AsksWhetherLockIsHeld(IPropertySymbol property) =>
        property.ContainingType?.ToDisplayString() switch
        {
            "System.Threading.ReaderWriterLockSlim" => property.Name is "IsReadLockHeld" or "IsWriteLockHeld" or "IsUpgradeableReadLockHeld",
            "System.Threading.ReaderWriterLock" => property.Name is "IsReaderLockHeld" or "IsWriterLockHeld",
            "System.Threading.Lock" or "System.Threading.SpinLock" => property.Name == "IsHeldByCurrentThread",
            _ => false,
        };

    /// <summary>
    /// True for a <c>TransactionScope</c> created without <c>TransactionScopeAsyncFlowOption.Enabled</c>: every
    /// constructor without that parameter, and one that gets anything but the constant <c>Enabled</c>. Such a
    /// scope must be disposed on the thread that created it.
    /// </summary>
    private static bool IsTransactionScopeBoundToItsThread(INamedTypeSymbol type, ImmutableArray<IArgumentOperation> arguments) =>
        type.ToDisplayString() == "System.Transactions.TransactionScope"
        && !arguments.Any(argument =>
            argument.Parameter?.Type.ToDisplayString() == "System.Transactions.TransactionScopeAsyncFlowOption"
            && argument.Value.ConstantValue is { HasValue: true, Value: TransactionScopeAsyncFlowOptionEnabled });

    /// <summary>The value of <c>TransactionScopeAsyncFlowOption.Enabled</c>.</summary>
    private const int TransactionScopeAsyncFlowOptionEnabled = 1;

    /// <summary>
    /// True for <c>new Mutex(true)</c>, <c>new Mutex(true, name, out created)</c> and <c>MutexAcl.Create(true, …)</c>:
    /// the creating thread owns the mutex unless <c>initiallyOwned</c> is the constant <c>false</c>.
    /// </summary>
    private static bool OwnsMutexFromTheStart(ImmutableArray<IArgumentOperation> arguments) =>
        arguments.Any(argument =>
            argument.Parameter?.Name == "initiallyOwned"
            && argument.Value.ConstantValue is not { HasValue: true, Value: false });

    private static bool MayBeMutex(ITypeSymbol? type) =>
        IsNamed(type, "System.Threading.WaitHandle") || IsMutex(type);

    private static bool IsMutex(ITypeSymbol? type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (IsNamed(current, "System.Threading.Mutex"))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Compares the type without its nullable annotation: a <c>Mutex?</c> is displayed as "System.Threading.Mutex?".</summary>
    private static bool IsNamed(ITypeSymbol? type, string fullName) =>
        type?.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString() == fullName;

    /// <summary>
    /// True when the member reads or writes per-thread state: a <c>[ThreadStatic]</c> field, an auto-property
    /// whose backing field is one (<c>[field: ThreadStatic]</c>), <c>ThreadLocal&lt;T&gt;.Value</c>, or a
    /// <c>Thread</c> data slot (<c>Thread.SetData</c>, <c>Thread.GetData</c>).
    /// Each thread has its own copy, so code that pairs a write before the blocking call with one after it
    /// ("_depth++; … ; _depth--;") would touch two different copies once the rest runs on another thread.
    /// <c>AsyncLocal&lt;T&gt;</c> follows the async flow and isn't affected.
    /// </summary>
    private static bool UsesThreadLocalState(IReadOnlyList<SyntaxNode> memberNodes, SemanticModel semanticModel, CancellationToken cancellationToken) =>
        memberNodes.OfType<SimpleNameSyntax>().Any(name => semanticModel.GetSymbolInfo(name, cancellationToken).Symbol switch
        {
            IFieldSymbol field => IsThreadStatic(field),
            IPropertySymbol { Name: "Value" } property when property.ContainingType?.OriginalDefinition.ToDisplayString() == "System.Threading.ThreadLocal<T>" => true,
            IPropertySymbol property => HasThreadStaticBackingField(property.OriginalDefinition),
            IMethodSymbol { Name: "SetData" or "GetData" } method => method.ContainingType?.ToDisplayString() == "System.Threading.Thread",
            _ => false,
        });

    private static bool IsThreadStatic(IFieldSymbol field) =>
        field.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == "System.ThreadStaticAttribute");

    /// <summary>The compiler-made field behind an auto-property takes the attributes written with <c>field:</c>.</summary>
    private static bool HasThreadStaticBackingField(IPropertySymbol property) =>
        property.ContainingType?.GetMembers().OfType<IFieldSymbol>().Any(field =>
            SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, property) && IsThreadStatic(field)) == true;

    /// <summary>
    /// True when the call sits in the <c>try</c> block of a try statement, in the same function, with a catch
    /// that can behave differently once <c>AggregateException</c> becomes the inner exception: one that catches a
    /// type other than <c>Exception</c> (<c>catch (TimeoutException)</c> starts matching, <c>catch
    /// (AggregateException)</c> stops), has a filter, reads its exception variable (a type test, the message, a
    /// log call all see a different object) or refers to <c>AggregateException</c>. Only a catch-all that never
    /// looks at the exception (<c>catch</c>, <c>catch (Exception)</c>) runs the same after the fix.
    /// </summary>
    private static bool CatchSeesDifferentException(SyntaxNode call, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        foreach (var ancestor in call.Ancestors())
        {
            switch (ancestor)
            {
                case AnonymousFunctionExpressionSyntax:
                case LocalFunctionStatementSyntax:
                case MemberDeclarationSyntax when ancestor is not GlobalStatementSyntax:
                    return false;
                case TryStatementSyntax tryStatement when tryStatement.Block.Span.Contains(call.Span)
                    && tryStatement.Catches.Any(catchClause => CatchesDifferently(catchClause, semanticModel, cancellationToken)):
                    return true;
            }
        }

        return false;
    }

    private static bool CatchesDifferently(CatchClauseSyntax catchClause, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        if (catchClause.Filter is not null)
        {
            return true;
        }

        if (catchClause.Declaration is { } declaration)
        {
            if (semanticModel.GetTypeInfo(declaration.Type, cancellationToken).Type?.ToDisplayString() != "System.Exception")
            {
                return true;
            }

            var variable = semanticModel.GetDeclaredSymbol(declaration, cancellationToken);
            if (variable is not null && catchClause.Block.DescendantNodes().OfType<IdentifierNameSyntax>().Any(name =>
                SymbolEqualityComparer.Default.Equals(semanticModel.GetSymbolInfo(name, cancellationToken).Symbol, variable)))
            {
                return true;
            }
        }

        return MentionsAggregateException(catchClause, semanticModel, cancellationToken);
    }

    private static bool MentionsAggregateException(CatchClauseSyntax catchClause, SemanticModel semanticModel, CancellationToken cancellationToken) =>
        catchClause.DescendantNodes().Any(node =>
            node is ExpressionSyntax
            && semanticModel.GetSymbolInfo(node, cancellationToken).Symbol switch
            {
                INamedTypeSymbol type => IsAggregateException(type),
                IPropertySymbol { Name: "InnerException" } property => property.ContainingType?.ToDisplayString() == "System.Exception",
                { ContainingType: { } containing } => IsAggregateException(containing),
                _ => false,
            });

    private static bool IsAggregateException(ITypeSymbol type) => type.ToDisplayString() == "System.AggregateException";

    private static bool IsValueTask(ITypeSymbol? type) =>
        type is INamedTypeSymbol { ConstructedFrom.MetadataName: "ValueTask`1" } named
        && named.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks";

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

    /// <param name="throwsAggregate">True for <c>.Result</c> and <c>.Wait()</c>, which on a Task wrap a failure in
    /// <c>AggregateException</c>; <c>GetAwaiter().GetResult()</c> throws the inner exception, as await does.</param>
    private static bool TryGetBlockingCall(
        SyntaxNode node,
        out ExpressionSyntax blockingCall,
        out ExpressionSyntax taskExpression,
        out bool throwsAggregate)
    {
        throwsAggregate = true;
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
                throwsAggregate = false;
                return true;

            default:
                blockingCall = null!;
                taskExpression = null!;
                return false;
        }
    }
}
