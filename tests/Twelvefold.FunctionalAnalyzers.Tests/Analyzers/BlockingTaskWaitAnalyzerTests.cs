using System.Diagnostics.CodeAnalysis;
using Twelvefold.FunctionalAnalyzers.Analyzers;
using Twelvefold.FunctionalAnalyzers.CodeFixes;
using Twelvefold.FunctionalAnalyzers.Tests.Verifiers;
using Xunit;

namespace Twelvefold.FunctionalAnalyzers.Tests.Analyzers;

[SuppressMessage("Usage", "CA1515:Consider making public types internal", Justification = "xUnit requires public test classes for discovery.")]
[Trait("Category", "Unit")]
public partial class BlockingTaskWaitAnalyzerTests
{
    private const string Usings = @"using System.Threading.Tasks;
using LanguageExt;
using LanguageExt.Common;
";

    [Fact]
    public async Task ReportsResultOnTaskOfLanguageExtType()
    {
        const string source = Usings + @"
public class Sample
{
    public async Task<Either<Error, int>> RunAsync(Task<Either<Error, int>> input)
    {
        return input[|.Result|];
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyDiagnosticAsync(source, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    [Fact]
    public async Task ReportsResultOnValueTaskOfOption()
    {
        const string source = Usings + @"
public class Sample
{
    public Option<int> Run(ValueTask<Option<int>> input)
    {
        return input[|.Result|];
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyDiagnosticAsync(source).ConfigureAwait(true);
    }

    [Fact]
    public async Task ReportsGetAwaiterGetResultOnTaskOfLanguageExtType()
    {
        const string source = Usings + @"
public class Sample
{
    public Fin<int> Run(Task<Fin<int>> input)
    {
        return input[|.GetAwaiter().GetResult()|];
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyDiagnosticAsync(source).ConfigureAwait(true);
    }

    [Fact]
    public async Task DoesNotReportResultOnPlainTask()
    {
        const string source = Usings + @"
public class Sample
{
    public int Run(Task<int> input)
    {
        return input.Result;
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoDiagnosticAsync(source).ConfigureAwait(true);
    }

    [Fact]
    public async Task DoesNotReportWaitOnPlainTask()
    {
        const string source = Usings + @"
public class Sample
{
    public void Run(Task input)
    {
        input.Wait();
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoDiagnosticAsync(source).ConfigureAwait(true);
    }

    [Fact]
    public async Task DoesNotReportWhenUsingAwait()
    {
        const string source = Usings + @"
public class Sample
{
    public async Task<Either<Error, int>> RunAsync(Task<Either<Error, int>> input)
    {
        return await input;
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoDiagnosticAsync(source).ConfigureAwait(true);
    }

    [Fact]
    public async Task ReportsConfigureAwaitGetAwaiterGetResultOnValueTask()
    {
        const string source = Usings + @"
public class Sample
{
    public Option<int> Run(ValueTask<Option<int>> input)
    {
        return input.ConfigureAwait(false)[|.GetAwaiter().GetResult()|];
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyDiagnosticAsync(source).ConfigureAwait(true);
    }

    [Fact]
    public async Task DoesNotReportConfigureAwaitGetAwaiterGetResultOnPlainTask()
    {
        const string source = Usings + @"
public class Sample
{
    public int Run(Task<int> input)
    {
        return input.ConfigureAwait(false).GetAwaiter().GetResult();
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoDiagnosticAsync(source).ConfigureAwait(true);
    }

    private const string ThreadingUsings = "using System;\nusing System.Threading;\n" + Usings;

    private static Task VerifyNoFixAsync(string source) =>
        AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoFixAsync(source, allowedCompilerDiagnostics: "CS1998");

    private static Task VerifyCodeFixAsync(string source, string fixedSource) =>
        AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource, allowedCompilerDiagnostics: "CS1998");

    private const string CollectionUsings = "using System;\nusing System.Collections.Generic;\n" + Usings;

    private static Task VerifyDiagnosticAsync(string source) =>
        AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyDiagnosticAsync(source, allowedCompilerDiagnostics: "CS1998");

    private static Task VerifyNoDiagnosticAsync(string source) =>
        AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoDiagnosticAsync(source, allowedCompilerDiagnostics: "CS1998");

    // BS-FN-001 / BS-RS-004: nameof only names the property; nothing runs.
    [Fact]
    public Task DoesNotReportInsideNameof() =>
        VerifyNoDiagnosticAsync(Usings + @"
public class Sample
{
    public string Name(Task<Option<int>> input) => nameof(input.Result);
}");

    // BS-FN-004: only Task.Wait blocks; a user method named Wait doesn't.
    [Fact]
    public Task DoesNotReportUserMethodNamedWait() =>
        VerifyNoDiagnosticAsync(Usings + @"
public static class Extensions
{
    public static void Wait(this Task<Option<int>> task, bool cancel) { }
}

public class Sample
{
    public void Run(Task<Option<int>> input) => input.Wait(cancel: true);
}");

    // D1 (BS-FN-002): a ContinueWith callback's own task has already finished.
    [Fact]
    public Task DoesNotReportContinueWithAntecedent() =>
        VerifyNoDiagnosticAsync(Usings + @"
public class Sample
{
    public Task<bool> Run(Task<Option<int>> input) =>
        input.ContinueWith(done => done.Result.IsSome);
}");

    [Fact]
    public Task ReportsOtherTaskInsideContinueWith() =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public Task<bool> Run(Task<Option<int>> input, Task<Option<int>> other) =>
        input.ContinueWith(done => other[|.Result|].IsSome);
}");

    // D2 (BS-RS-007): an expression tree describes the call; it never runs it (Moq's Setup, for example).
    [Fact]
    public Task DoesNotReportInsideExpressionTree() =>
        VerifyNoDiagnosticAsync("using System;\nusing System.Linq.Expressions;\n" + Usings + @"
public class Sample
{
    public Expression<Func<Task<Option<int>>, Option<int>>> Describe() => task => task.Result;
}");

    // BS-FN-005: ?. blocks the same way.
    [Fact]
    public Task ReportsNullConditionalBlocking() =>
        VerifyDiagnosticAsync(Usings + @"
#nullable enable
public class Sample
{
    public Option<int>? Result(Task<Option<int>>? input) => input?[|.Result|];

    public void Wait(Task<Option<int>>? input) => input?[|.Wait()|];

    public Option<int>? GetResult(Task<Option<int>>? input) => input?[|.GetAwaiter().GetResult()|];
}");

    // BS-RS-008: a property pattern reads Result too.
    [Fact]
    public Task ReportsResultInPropertyPattern() =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public bool Extended(Task<Option<int>> input) => input is { [|Result|].IsSome: true };

    public bool Nested(Task<Option<int>> input) => input is { [|Result|]: { IsSome: true } };
}");

    // BS-FN-009: a nullable LanguageExt struct is still a LanguageExt result.
    [Fact]
    public Task ReportsTaskOfNullableLanguageExtStruct() =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public Option<int>? Run(Task<Option<int>?> input) => input[|.Result|];
}");

    // Matching the symbol, not the receiver's declared type: a Task subclass blocks the same way.
    [Fact]
    public Task ReportsResultOnTaskSubclass() =>
        VerifyDiagnosticAsync(Usings + @"
public class LoadTask : Task<Option<int>>
{
    public LoadTask() : base(() => Option<int>.None) { }
}

public class Sample
{
    public Option<int> Run(LoadTask input) => input[|.Result|];
}");

    // BS-UX-004: only the blocking part is underlined, not the receiver.
    [Fact]
    public Task ReportsOnlyTheBlockingPartOfAMultiLineReceiver() =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public Option<int> Run() =>
        Task.Run(() =>
        {
            return Option<int>.None;
        })[|.Result|];
}");

    // PR #10 review: only a call blocks. Converting Wait or GetResult to a delegate doesn't.
    [Fact]
    public Task DoesNotReportMethodGroups() =>
        VerifyNoDiagnosticAsync("using System;\n" + Usings + @"
public class Sample
{
    public Action Waiter(Task<Option<int>> input) => input.Wait;

    public Func<Option<int>> Getter(Task<Option<int>> input) => input.GetAwaiter().GetResult;
}");

    // Custom awaiters are reported too (PR #12 review): which of an awaiter's tasks has finished needs flow analysis
    // the rule doesn't do, and an exemption added after 1.0 reports in fewer places, which isn't breaking. The docs
    // show the pragma to use in a custom awaiter.
    [Fact]
    public Task ReportsGetResultOnAStoredAwaiterInACustomAwaiter() =>
        VerifyDiagnosticAsync("using System;\nusing System.Runtime.CompilerServices;\n" + Usings + @"
public readonly struct ForwardingAwaiter : INotifyCompletion
{
    private readonly TaskAwaiter<Option<int>> _inner;

    public ForwardingAwaiter(Task<Option<int>> task) => _inner = task.GetAwaiter();

    public bool IsCompleted => _inner.IsCompleted;

    public Option<int> GetResult() => _inner[|.GetResult()|];

    public void OnCompleted(Action continuation) => _inner.OnCompleted(continuation);
}");

    // PR #11 review (P1): parentheses or ! around the GetAwaiter() call don't hide it.
    [Fact]
    public Task ReportsGetResultThroughParenthesesAndNullForgiving() =>
        VerifyDiagnosticAsync(Usings + @"
#nullable enable
public class Sample
{
    public Option<int> Parenthesized(Task<Option<int>> input) => (input.GetAwaiter())[|.GetResult()|];

    public Option<int> NullForgiving(Task<Option<int>> input) => input.GetAwaiter()![|.GetResult()|];
}");

    // PR #11 review: an awaiter in a local or parameter blocks like the chained call. Only an awaiter kept in a field
    // (a custom awaiter forwarding once the task is done) isn't reported.
    [Fact]
    public Task ReportsGetResultOnAwaiterInLocalOrParameter() =>
        VerifyDiagnosticAsync("using System.Runtime.CompilerServices;\n" + Usings + @"
public class Sample
{
    public Option<int> Local(Task<Option<int>> input)
    {
        var awaiter = input.GetAwaiter();
        return awaiter[|.GetResult()|];
    }

    public Option<int> Parameter(TaskAwaiter<Option<int>> awaiter) => awaiter[|.GetResult()|];
}");

    // PR #11 review: outside a custom awaiter, GetResult on any task awaiter blocks, whatever holds the awaiter.
    [Fact]
    public Task ReportsGetResultOnAwaiterHeldAnywhereOutsideACustomAwaiter() =>
        VerifyDiagnosticAsync("using System.Runtime.CompilerServices;\n" + Usings + @"
public class Sample
{
    private readonly TaskAwaiter<Option<int>> _awaiter;
    private readonly TaskAwaiter<Option<int>>[] _awaiters = new TaskAwaiter<Option<int>>[1];

    public Sample(Task<Option<int>> task) => _awaiter = task.GetAwaiter();

    private TaskAwaiter<Option<int>> Awaiter => _awaiter;

    private TaskAwaiter<Option<int>> MakeAwaiter() => _awaiter;

    public Option<int> Field() => _awaiter[|.GetResult()|];

    public Option<int> Property() => Awaiter[|.GetResult()|];

    public Option<int> Call() => MakeAwaiter()[|.GetResult()|];

    public Option<int> Element() => _awaiters[0][|.GetResult()|];
}");

    [Fact]
    public Task ReportsGetResultForwardedInsideACustomAwaiter() =>
        VerifyDiagnosticAsync("using System;\nusing System.Runtime.CompilerServices;\n" + Usings + @"
public readonly struct TaskForwardingAwaiter : INotifyCompletion
{
    private readonly Task<Option<int>> _task;

    public TaskForwardingAwaiter(Task<Option<int>> task) => _task = task;

    public bool IsCompleted => _task.IsCompleted;

    public Option<int> GetResult() => _task[|.GetAwaiter().GetResult()|];

    public void OnCompleted(Action continuation) => _task.GetAwaiter().OnCompleted(continuation);
}");

    [Fact]
    public Task ReportsEveryTaskInsideACustomAwaitersGetResult() =>
        VerifyDiagnosticAsync("using System;\nusing System.Runtime.CompilerServices;\n" + Usings + @"
public readonly struct LoadingAwaiter : INotifyCompletion
{
    private readonly Task<Option<int>> _task;
    private readonly Func<Task<Option<int>>> _fallback;

    public LoadingAwaiter(Task<Option<int>> task, Func<Task<Option<int>>> fallback)
    {
        _task = task;
        _fallback = fallback;
    }

    public bool IsCompleted => _task.IsCompleted;

    public Option<int> GetResult() =>
        _task[|.GetAwaiter().GetResult()|].IsSome ? _task[|.GetAwaiter().GetResult()|] : _fallback()[|.GetAwaiter().GetResult()|];

    public void OnCompleted(Action continuation) => _task.GetAwaiter().OnCompleted(continuation);
}");

    [Fact]
    public Task ReportsResultAndWaitInsideACustomAwaiter() =>
        VerifyDiagnosticAsync("using System;\nusing System.Runtime.CompilerServices;\n" + Usings + @"
public sealed class ResultAwaiter : INotifyCompletion
{
    private readonly Task<Option<int>> _task;

    public ResultAwaiter(Task<Option<int>> task) => _task = task;

    private Task<Option<int>> Task => _task;

    public bool IsCompleted => _task.IsCompleted;

    public Option<int> GetResult()
    {
        this.Task[|.Wait()|];
        return _task[|.Result|];
    }

    public void OnCompleted(Action continuation) => _task.GetAwaiter().OnCompleted(continuation);
}");

    // The fact the test above rests on, checked where it shows: at run time.
    [Fact]
    public void ValueTaskResultThrowsTheInnerExceptionAndTaskResultWrapsIt()
    {
        var task = Task.FromException<int>(new TimeoutException());
        var valueTask = new ValueTask<int>(task);

#pragma warning disable xUnit1031, CA2012, VSTHRD002, VSTHRD104 // blocking on purpose: this is what the rule's fix replaces
        Assert.Throws<TimeoutException>(() => valueTask.Result);
        Assert.Throws<AggregateException>(() => task.Result);
#pragma warning restore xUnit1031, CA2012, VSTHRD002, VSTHRD104
    }

    // #15 review: a case where the fix changes what runs, with or without a try around the call. A
    // ValueTask backed by a source (not a Task) that hasn't finished doesn't block on Result: reading it then is
    // a misuse (CA2012), and the usual source throws. After the fix the code waits and gets the value. The fix
    // is offered anyway, and TFP003.md says so.
    [Fact]
    public async Task ResultOnAnUnfinishedSourceBackedValueTaskThrowsInsteadOfBlocking()
    {
        var source = new ManualSource();

#pragma warning disable xUnit1031, CA2012, VSTHRD002, VSTHRD104 // misuse on purpose: this is what the rule's fix replaces
        Assert.Throws<InvalidOperationException>(() => source.Read().Result);
        Assert.Throws<InvalidOperationException>(() => source.Read().GetAwaiter().GetResult());
#pragma warning restore xUnit1031, CA2012, VSTHRD002, VSTHRD104

        // Start waiting while the source is still pending, as an await at that point would, then complete it.
        var pending = source.Read().AsTask();
        Assert.False(pending.IsCompleted);
        source.Complete(42);
        Assert.Equal(42, await pending.ConfigureAwait(true));
    }

    private sealed class ManualSource : System.Threading.Tasks.Sources.IValueTaskSource<int>
    {
        private System.Threading.Tasks.Sources.ManualResetValueTaskSourceCore<int> _core;

        public ValueTask<int> Read() => new(this, _core.Version);

        public void Complete(int value) => _core.SetResult(value);

        public int GetResult(short token) => _core.GetResult(token);

        public System.Threading.Tasks.Sources.ValueTaskSourceStatus GetStatus(short token) => _core.GetStatus(token);

        public void OnCompleted(Action<object?> continuation, object? state, short token, System.Threading.Tasks.Sources.ValueTaskSourceOnCompletedFlags flags) =>
            _core.OnCompleted(continuation, state, token, flags);
    }

    // BS2-FN-001: every reported way of reading the callback's own task parameter is skipped, not only ".Result"
    // written straight on it. The task has finished whichever way it is read.
    [Theory]
    [InlineData("done is { Result.IsSome: true }")]
    [InlineData("done is { Result: { IsSome: true } }")]
    [InlineData("done is not { Result.IsNone: true }")]
    [InlineData("(done) is { Result.IsSome: true } or { Result.IsNone: true }")]
    [InlineData("done switch { { Result.IsSome: true } => true, _ => false }")]
    [InlineData("done.ConfigureAwait(false).GetAwaiter().GetResult().IsSome")]
    [InlineData("done?.ConfigureAwait(false).GetAwaiter().GetResult().IsSome ?? false")]
    [InlineData("done.GetAwaiter().GetResult().IsSome")]
    [InlineData("(done).Result.IsSome")]
    [InlineData("done!.Result.IsSome")]
    [InlineData("done?.Result.IsSome ?? false")]
    // BS2-FN-005: white space between "?" and "." doesn't hide the parameter.
    [InlineData("done? .Result.IsSome ?? false")]
    [InlineData("done.Wait(100)")]
    public Task DoesNotReportAnyReadOfTheContinueWithAntecedent(string read) =>
        VerifyNoDiagnosticAsync(Usings + @"
public class Sample
{
    public Task<bool> Run(Task<Option<int>> input) =>
        input.ContinueWith(done => " + read + @");
}");

    [Fact]
    public Task DoesNotReportContinueWithAntecedentInSwitchStatementPattern() =>
        VerifyNoDiagnosticAsync(Usings + @"
public class Sample
{
    public Task<bool> Run(Task<Option<int>> input) =>
        input.ContinueWith(done =>
        {
            switch (done)
            {
                case { Result.IsSome: true }:
                    return true;
                default:
                    return false;
            }
        });
}");

    // Only the callback's own parameter has finished. Another task matched by a pattern in the callback hasn't,
    // and neither has a task one level down in a pattern on the parameter.
    [Fact]
    public Task ReportsPatternOnAnotherTaskInsideContinueWith() =>
        VerifyDiagnosticAsync(Usings + @"
public class Holder
{
    public Task<Option<int>> Inner { get; set; } = Task.FromResult(Option<int>.None);
}

public class Sample
{
    public Task<bool> Other(Task<Option<int>> input, Task<Option<int>> other) =>
        input.ContinueWith(done => other is { [|Result|].IsSome: true });

    public Task<bool> Nested(Task<Holder> input) =>
        input.ContinueWith(done => done is { Result: { Inner: { [|Result|].IsSome: true } } });

    public Task<bool> Configured(Task<Option<int>> input, Task<Option<int>> other) =>
        input.ContinueWith(done => other.ConfigureAwait(false)[|.GetAwaiter().GetResult()|].IsSome);
}");

    // Owner call 2026-11-13 (BS2-FN-001): the same task read through the outer variable stays reported in 1.0.
    [Fact]
    public Task ReportsOuterTaskVariableInsideContinueWith() =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public Task<bool> Run(Task<Option<int>> input) =>
        input.ContinueWith(_ => input[|.Result|].IsSome);
}");

    // BS2-FN-002: a query over IQueryable is an expression tree too, though no lambda is written.
    [Theory]
    [InlineData("from task in query select task.Result")]
    [InlineData("from task in query where task.Result.IsSome select task.Result")]
    [InlineData("from task in query let value = task.Result select value")]
    [InlineData("from task in query orderby task.Result.IsSome select task.Result")]
    [InlineData("query.Select(task => task.Result)")]
    [InlineData("query.Where(task => task.Result.IsSome).Select(task => task.GetAwaiter().GetResult())")]
    public Task DoesNotReportInsideQueryOverQueryable(string query) =>
        VerifyNoDiagnosticAsync("using System.Linq;\n" + Usings + @"
public class Sample
{
    public IQueryable<Option<int>> Describe(IQueryable<Task<Option<int>>> query) => " + query + @";
}");

    // The same query over IEnumerable compiles to delegates, which run.
    [Fact]
    public Task ReportsInsideQueryOverEnumerable() =>
        VerifyDiagnosticAsync("using System.Collections.Generic;\nusing System.Linq;\n" + Usings + @"
public class Sample
{
    public IEnumerable<Option<int>> Select(IEnumerable<Task<Option<int>>> tasks) =>
        from task in tasks select task[|.Result|];

    public IEnumerable<Option<int>> Where(IEnumerable<Task<Option<int>>> tasks) =>
        from task in tasks where task[|.Result|].IsSome select task[|.Result|];
}");

    // BS2-FN-003: Wait binds to Task.Wait through the constraint, as Result does.
    [Fact]
    public Task ReportsWaitOnTypeParameterConstrainedToLanguageExtTask() =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public void Direct<T>(T input) where T : Task<Option<int>> => input[|.Wait()|];

    public bool Timed<T>(T input) where T : Task<Option<int>> => input[|.Wait(100)|];

    public void Indirect<T, U>(U input) where T : Task<Option<int>> where U : T => input[|.Wait()|];

    public Option<int> Result<T>(T input) where T : Task<Option<int>> => input[|.Result|];

    public Option<int> GetResult<T>(T input) where T : Task<Option<int>> => input[|.GetAwaiter().GetResult()|];
}");

    [Fact]
    public Task DoesNotReportWaitOnTypeParameterConstrainedToPlainTask() =>
        VerifyNoDiagnosticAsync(Usings + @"
public class Sample
{
    public void Plain<T>(T input) where T : Task => input.Wait();

    public void OfInt<T>(T input) where T : Task<int> => input.Wait();
}");

    // A constraint circle doesn't compile (CS0454), but analyzers run on code as it is typed.
    [Fact]
    public async Task SurvivesACircularConstraint()
    {
        var diagnostics = await DiagnosticRunner.GetDiagnosticsWithLanguageExtAsync(
            new BlockingTaskWaitAnalyzer(),
            Usings + @"
public class Sample
{
    public void Run<T, U>(T input) where T : Task<int>, U where U : T => input.Wait();
}");

        Assert.Empty(diagnostics);
    }

    // BS2-FN-005: "?" and "." are two tokens; white space or a line break between them changes nothing.
    [Fact]
    public Task ReportsNullConditionalBlockingWithSpaceBeforeTheDot() =>
        VerifyDiagnosticAsync(Usings + @"
#nullable enable
public class Sample
{
    public void Wait(Task<Option<int>>? input) => input? [|.Wait()|];

    public void Split(Task<Option<int>>? input) => input?
        [|.Wait()|];

    public Option<int>? Result(Task<Option<int>>? input) => input? [|.Result|];

    public Option<int>? GetResult(Task<Option<int>>? input) => input? [|.GetAwaiter().GetResult()|];
}");

    // BS2-FN-004: inside a Task subclass, Result and Wait() without "this." read the same task.
    [Fact]
    public Task ReportsImplicitThisInsideTaskSubclass() =>
        VerifyDiagnosticAsync(Usings + @"
public class LoadTask : Task<Option<int>>
{
    public LoadTask() : base(() => Option<int>.None) { }

    public Option<int> Read() => [|Result|];

    public bool Check() => [|Result|].IsSome;

    public void Block() => [|Wait()|];

    public bool Timed() => [|Wait(100)|];

    public Option<int> Explicit() => this[|.Result|];

    public string Name() => nameof(Result);

    public System.Action Group() => Wait;
}");

    [Fact]
    public Task DoesNotReportOtherThingsNamedResultOrWait() =>
        VerifyNoDiagnosticAsync(Usings + @"
public class PlainTask : Task<int>
{
    public PlainTask() : base(() => 0) { }

    public int Read() => Result;

    public void Block() => Wait();
}

public class Sample
{
    private Option<int> Result => Option<int>.None;

    private void Wait() { }

    public Option<int> Run()
    {
        Wait();
        return Result;
    }
}");

    private const string TransactionUsings = "using System.Transactions;\n" + ThreadingUsings;

    private const string LinqUsings = "using System.Linq;\n" + CollectionUsings;

    // Run-time facts the guards above rest on.

    /// <summary>Creates something on one thread and disposes it on another; returns what the dispose threw.</summary>
    private static Exception? DisposeOnAnotherThread(Func<IDisposable> create)
    {
        Exception? thrown = null;
        var owner = new Thread(() =>
        {
            var disposable = create();
            var other = new Thread(() => thrown = Record.Exception(disposable.Dispose));
            other.Start();
            other.Join();
            if (thrown is not null)
            {
                disposable.Dispose(); // the failed dispose left it open; close it where it was created
            }
        });
        owner.Start();
        owner.Join();
        return thrown;
    }

    [Fact]
    public void ATransactionScopeThatDoesNotFlowMustBeDisposedOnItsOwnThread()
    {
        Assert.IsType<InvalidOperationException>(DisposeOnAnotherThread(() => new System.Transactions.TransactionScope()));
        Assert.Null(DisposeOnAnotherThread(() =>
            new System.Transactions.TransactionScope(System.Transactions.TransactionScopeAsyncFlowOption.Enabled)));
    }

    [Fact]
    public void SuppressedFlowMustBeRestoredOnItsOwnThread() =>
        Assert.IsType<InvalidOperationException>(DisposeOnAnotherThread(() => ExecutionContext.SuppressFlow()));

    [Fact]
    public void RestoringAFlowThatThisThreadDidNotSuppressThrows()
    {
        Exception? thrown = null;
        var other = new Thread(() => thrown = Record.Exception(ExecutionContext.RestoreFlow));
        other.Start();
        other.Join();

        Assert.IsType<InvalidOperationException>(thrown);
    }

    [Fact]
    public async Task AwaitingStartNewWithAnAsyncLambdaWaitsForTheOuterTaskOnly()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var total = 0;

        var inner = await Task.Factory.StartNew(
            async () =>
            {
                await gate.Task.ConfigureAwait(false);
                Volatile.Write(ref total, 10);
            },
            CancellationToken.None,
            TaskCreationOptions.None,
            TaskScheduler.Default).ConfigureAwait(true);

        Assert.Equal(0, Volatile.Read(ref total)); // the outer task is done; the lambda is still waiting
        gate.SetResult();
        await inner.ConfigureAwait(true);
        Assert.Equal(10, Volatile.Read(ref total));
    }

    [field: ThreadStatic]
    private static int PerThread { get; set; }

    [Fact]
    public void AnAutoPropertyWithAThreadStaticBackingFieldHasOneValuePerThread()
    {
        PerThread = 5;
        var seenOnOtherThread = -1;
        var other = new Thread(() => seenOnOtherThread = PerThread);
        other.Start();
        other.Join();

        Assert.Equal(5, PerThread);
        Assert.Equal(0, seenOnOtherThread);
    }

    [Fact]
    public void AMonitorIsHeldByTheThreadThatEnteredItOnly()
    {
        var gate = new object();
        var heldOnOtherThread = true;
        lock (gate)
        {
            var other = new Thread(() => heldOnOtherThread = Monitor.IsEntered(gate));
            other.Start();
            other.Join();
            Assert.True(Monitor.IsEntered(gate));
        }

        Assert.False(heldOnOtherThread);
    }

    private static string Crlf(string source) => source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);

    // ---- Break-squad run 3, PR I: rule accuracy ----

    // BS3-FN-001: a type parameter is not a LanguageExt type, wherever the generic code is declared. Its
    // "namespace" is the namespace of the method or class that declares it, so helpers written in a
    // LanguageExt.* namespace had every generic task flagged.
    [Theory]
    [InlineData("public static T Block<T>(this Task<T> task) => task.Result;")]
    [InlineData("public static void Join<T>(this Task<T> task) { task.Wait(); }")]
    [InlineData("public static T Sync<T>(this ValueTask<T> task) => task.GetAwaiter().GetResult();")]
    [InlineData("public static T First<T>(Task<T>[] tasks) => tasks[0].Result;")]
    public Task DoesNotReportTaskOfATypeParameterDeclaredInALanguageExtNamespace(string helper) =>
        VerifyNoDiagnosticAsync(Usings + @"
namespace LanguageExt.MyExtensions
{
    public static class TaskHelpers
    {
        " + helper + @"
    }

    public class Box<T>
    {
        public T Get(Task<T> task) => task.Result;
    }
}

namespace LanguageExt
{
    public static class MoreTaskHelpers
    {
        public static T Unwrap<T>(Task<T> task) => task.Result;
    }
}");

    // The same helpers still report a task of a LanguageExt type.
    [Fact]
    public Task ReportsTaskOfLanguageExtTypeInsideALanguageExtNamespace() =>
        VerifyDiagnosticAsync(Usings + @"
namespace LanguageExt.MyExtensions
{
    public static class TaskHelpers
    {
        public static Option<T> Block<T>(this Task<Option<T>> task) => task[|.Result|];
    }
}");

    // BS3-FN-007: the callback is the same callback when it is wrapped in a delegate creation.
    [Theory]
    [InlineData("new Func<Task<Option<int>>, Option<int>>(done => done.Result)")]
    [InlineData("(new Func<Task<Option<int>>, Option<int>>(done => done.Result))")]
    [InlineData("new Func<Task<Option<int>>, Option<int>>(delegate (Task<Option<int>> done) { return done.Result; })")]
    public Task DoesNotReportContinueWithAntecedentInsideADelegateCreation(string callback) =>
        VerifyNoDiagnosticAsync(CollectionUsings + @"
public class Sample
{
    public Task<Option<int>> Run(Task<Option<int>> task) => task.ContinueWith(" + callback + @");
}");

    // BS3-FN-009 (owner call D8.5): only the continuation gets the finished task. A lambda passed as the state
    // object is a delegate like any other, and whoever calls it can hand it a task that hasn't finished.
    [Fact]
    public Task ReportsALambdaPassedAsTheContinueWithState() =>
        VerifyDiagnosticAsync(CollectionUsings + @"
public class Sample
{
    public Task<int> Run(Task<Option<int>> task) =>
        task.ContinueWith((done, state) => 1, (Func<Task<Option<int>>, Option<int>>)(other => other[|.Result|]));
}");

    // BS3-RS-005 (owner call D8.4): the constraint walk has no depth limit. A chain of 17 type parameters is
    // valid code, and Wait() on it is reported like Result.
    [Fact]
    public Task ReportsWaitThroughALongChainOfConstraints()
    {
        var names = Enumerable.Range(0, 17).Select(i => "T" + i).ToList();
        var constraints = string.Concat(names.Take(16).Select((name, i) => $" where {name} : {names[i + 1]}"))
            + " where T16 : Task<Option<int>>";

        return VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public void Run<" + string.Join(", ", names) + ">(T0 input)" + constraints + @"
    {
        input[|.Wait()|];
    }
}");
    }

    // The walk visits each type parameter once. Without that, type parameters that are each constrained to all
    // the later ones cost a path per combination, for every call: with these 23, about half a second per call.
    // The test compares many calls with one call on the same declaration, so it doesn't depend on how fast the
    // machine compiles: the calls add about 15 s without the visited set and next to nothing with it.
    [Fact]
    public async Task ConstraintWalkVisitsEachTypeParameterOnce()
    {
        static async Task<TimeSpan> MeasureAsync(int calls)
        {
            const int count = 23;
            var names = Enumerable.Range(0, count).Select(i => "T" + i).ToList();
            var constraints = string.Concat(names.Take(count - 1).Select((name, i) => $" where {name} : {string.Join(", ", names.Skip(i + 1))}"))
                + $" where T{count - 1} : Task<int>";
            var source = Usings + @"
public class Sample
{
    public void Run<" + string.Join(", ", names) + ">(T0 input)" + constraints + @"
    {
" + string.Concat(Enumerable.Repeat("        input.Wait();\n", calls)) + @"    }
}";

            var timer = System.Diagnostics.Stopwatch.StartNew();
            var diagnostics = await DiagnosticRunner.GetDiagnosticsWithLanguageExtAsync(new BlockingTaskWaitAnalyzer(), source).ConfigureAwait(false);
            Assert.Empty(diagnostics);
            return timer.Elapsed;
        }

        var oneCall = await MeasureAsync(1).ConfigureAwait(true);
        var manyCalls = await MeasureAsync(30).ConfigureAwait(true);

        Assert.True(
            manyCalls < (oneCall * 3) + TimeSpan.FromSeconds(3),
            $"30 calls took {manyCalls}, one call {oneCall}");
    }

    // Forms on the callback's own parameter that TFP003.md lists as still flagged (post-1.0 backlog).
    [Theory]
    [InlineData("done => { var awaiter = done.GetAwaiter(); return awaiter[|.GetResult()|]; }")]
    [InlineData("done => ((Task<Option<int>>)done)[|.Result|]")]
    [InlineData("done => (done as Task<Option<int>>)[|.Result|]")]
    public Task ReportsOtherFormsOnTheContinueWithParameter(string callback) =>
        VerifyDiagnosticAsync(CollectionUsings + @"
public class Sample
{
    public Task<Option<int>> Run(Task<Option<int>> task) => task.ContinueWith(" + callback + @");
}");

    // ---- A result built from a LanguageExt type ----

    // Task.WhenAll over tasks of Either gives a task of Either[]: blocking on it blocks on every one of them.
    // The same goes for a collection, a tuple or any generic type with a LanguageExt type among its type
    // arguments, at any depth, and for all three blocking forms.
    [Fact]
    public Task ReportsTaskOfATypeBuiltFromALanguageExtType() =>
        VerifyDiagnosticAsync(CollectionUsings + @"
public class Box<T>
{
    public class Item { }
}

public class Sample
{
    public void Run(
        Task<Either<Error, int>> first,
        Task<Either<Error, int>> second,
        Task<List<Option<int>>> list,
        Task<(Either<Error, int> Value, int Count)> pair,
        Task<Dictionary<string, List<Fin<int>>>> map,
        ValueTask<Option<int>[]> array,
        Task<Option<int>[][]> jagged,
        Task<Box<Option<int>>.Item> nested,
        Task<Option<int>?[]> nullable)
    {
        var all = Task.WhenAll(first, second)[|.Result|];
        var any = Task.WhenAny(first, second)[|.Result|];
        var items = list[|.Result|];
        var both = pair[|.GetAwaiter().GetResult()|];
        map[|.Wait()|];
        var values = array[|.Result|];
        var rows = jagged.ConfigureAwait(false)[|.GetAwaiter().GetResult()|];
        var item = nested[|.Result|];
        var maybe = nullable?[|.Result|];
    }

    public void Constrained<T>(T input) where T : Task<Option<int>[]> => input[|.Wait()|];
}");

    // What isn't built from one stays out of scope, as a plain Task<int> does. A type parameter is still not a
    // LanguageExt type, also inside an array or a collection and in code declared in a LanguageExt namespace.
    [Fact]
    public Task DoesNotReportTaskOfATypeBuiltFromPlainTypes() =>
        VerifyNoDiagnosticAsync(CollectionUsings + @"
namespace LanguageExt.MyExtensions
{
    public class Sample<T>
    {
        public void Run(
            Task<int[]> ints,
            Task<List<string>> strings,
            Task<(int Count, string Name)> pair,
            Task<Dictionary<string, List<int>>> map,
            Task<T[]> generic,
            Task<List<T>> genericList,
            Task<Task<int>> nested)
        {
            var a = ints.Result;
            var b = strings.Result;
            var c = pair.GetAwaiter().GetResult();
            map.Wait();
            var d = generic.Result;
            var e = genericList.Result;
            var f = nested.Result;
            var g = Task.WhenAll(ints, ints).Result;
        }

        public void Constrained<U>(U input) where U : Task<T[]> => input.Wait();
    }
}");
}
