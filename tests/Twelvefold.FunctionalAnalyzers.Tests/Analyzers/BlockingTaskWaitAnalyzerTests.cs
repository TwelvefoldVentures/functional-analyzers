using System.Diagnostics.CodeAnalysis;
using Twelvefold.FunctionalAnalyzers.Analyzers;
using Twelvefold.FunctionalAnalyzers.CodeFixes;
using Twelvefold.FunctionalAnalyzers.Tests.Verifiers;
using Xunit;

namespace Twelvefold.FunctionalAnalyzers.Tests.Analyzers;

[SuppressMessage("Usage", "CA1515:Consider making public types internal", Justification = "xUnit requires public test classes for discovery.")]
[Trait("Category", "Unit")]
public class BlockingTaskWaitAnalyzerTests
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
    public async Task CodeFixReplacesResultWithAwait()
    {
        const string source = Usings + @"
public class Sample
{
    public async Task<Either<Error, int>> RunAsync(Task<Either<Error, int>> input)
    {
        return input[|.Result|];
    }
}";

        const string fixedSource = Usings + @"
public class Sample
{
    public async Task<Either<Error, int>> RunAsync(Task<Either<Error, int>> input)
    {
        return await input;
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    [Fact]
    public async Task CodeFixReplacesWaitInvocationWithAwait()
    {
        const string source = Usings + @"
public class Sample
{
    public async Task RunAsync(Task<Option<int>> input)
    {
        input[|.Wait()|];
    }
}";

        const string fixedSource = Usings + @"
public class Sample
{
    public async Task RunAsync(Task<Option<int>> input)
    {
        await input;
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    [Fact]
    public async Task CodeFixReplacesGetAwaiterGetResultWithAwait()
    {
        const string source = Usings + @"
public class Sample
{
    public async Task<Fin<int>> RunAsync(Task<Fin<int>> input)
    {
        return input[|.GetAwaiter().GetResult()|];
    }
}";

        const string fixedSource = Usings + @"
public class Sample
{
    public async Task<Fin<int>> RunAsync(Task<Fin<int>> input)
    {
        return await input;
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    [Fact]
    public async Task NoCodeFixOutsideAsyncMethod()
    {
        const string source = Usings + @"
public class Sample
{
    public Option<int> Run(Task<Option<int>> input)
    {
        return input[|.Result|];
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoFixAsync(source).ConfigureAwait(true);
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

    // await binds looser than member access, so await input.IsRight would mean await (input.IsRight).
    [Fact]
    public async Task CodeFixParenthesizesAwaitBeforeMemberAccess()
    {
        const string source = Usings + @"
public class Sample
{
    public async Task<bool> RunAsync(Task<Either<Error, int>> input)
    {
        return input[|.Result|].IsRight;
    }
}";

        const string fixedSource = Usings + @"
public class Sample
{
    public async Task<bool> RunAsync(Task<Either<Error, int>> input)
    {
        return (await input).IsRight;
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    [Fact]
    public async Task CodeFixParenthesizesAwaitBeforeInvocation()
    {
        const string source = Usings + @"
public class Sample
{
    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        return input[|.GetAwaiter().GetResult()|].IfNone(0);
    }
}";

        const string fixedSource = Usings + @"
public class Sample
{
    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        return (await input).IfNone(0);
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    // Wait(timeout) returns bool; replacing it with await would change the type and drop the timeout.
    [Fact]
    public async Task NoCodeFixForWaitWithTimeout()
    {
        const string source = Usings + @"
public class Sample
{
    public async Task<bool> RunAsync(Task<Option<int>> input)
    {
        return input[|.Wait(1000)|];
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoFixAsync(source, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    // holder?.Task.Result: the task is a member binding inside a conditional access; "await .Task" doesn't parse.
    [Fact]
    public async Task NoCodeFixInsideConditionalAccess()
    {
        const string source = Usings + @"
public class Holder
{
    public Task<Option<int>> Task { get; } = null!;
}

public class Sample
{
    public async Task<Option<int>?> RunAsync(Holder holder)
    {
        return holder?.Task[|.Result|];
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoFixAsync(source, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    // C# forbids await in some places inside an async method; the fix must not emit it there.
    [Theory]
    [InlineData("lock (gate) { value = input[|.Result|]; }")]
    [InlineData("try { } catch (System.Exception) when (input[|.Result|].IsSome) { value = default; }")]
    [InlineData("value = (from a in new[] { 1 } from b in new[] { input[|.Result|] } select b).First();")]
    public async Task NoCodeFixWhereAwaitIsNotAllowed(string statement)
    {
        var source = "using System.Linq;\n" + Usings + @"
public class Sample
{
    private readonly object gate = new object();
    private Option<int> value;

    public object Gate => gate;

    public Option<int> Value => value;

    public async Task RunAsync(Task<Option<int>> input)
    {
        " + statement + @"
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoFixAsync(source, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    [Fact]
    public async Task CodeFixParenthesizesAwaitBeforeConditionalAccess()
    {
        const string source = Usings + @"
public class Sample
{
    public async Task<string> RunAsync(Task<Error> input)
    {
        return input[|.Result|]?.Message;
    }
}";

        const string fixedSource = Usings + @"
public class Sample
{
    public async Task<string> RunAsync(Task<Error> input)
    {
        return (await input)?.Message;
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    [Fact]
    public async Task CodeFixParenthesizesAwaitBeforeNullForgiving()
    {
        const string source = Usings + @"
public class Sample
{
    public async Task<Error> RunAsync(Task<Error> input)
    {
        return input[|.Result|]!;
    }
}";

        const string fixedSource = Usings + @"
public class Sample
{
    public async Task<Error> RunAsync(Task<Error> input)
    {
        return (await input)!;
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    [Fact]
    public async Task NoCodeFixForGetAwaiterInsideConditionalAccess()
    {
        const string source = Usings + @"
public class Holder
{
    public Task<Option<int>> GetTask() => null;
}

public class Sample
{
    public async Task<Option<int>?> RunAsync(Holder holder)
    {
        return holder?.GetTask()[|.GetAwaiter().GetResult()|];
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoFixAsync(source, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    // The null-forgiving ! must not hide the ?. binding: "await .Task!" doesn't parse either.
    [Fact]
    public async Task NoCodeFixInsideConditionalAccessThroughNullForgiving()
    {
        const string source = Usings + @"
public class Holder
{
    public Task<Option<int>> Task { get; } = null;
}

public class Sample
{
    public async Task<Option<int>?> RunAsync(Holder holder)
    {
        return holder?.Task![|.Result|];
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoFixAsync(source, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    // An unsafe method or type makes the whole body an unsafe context, where await isn't allowed (CS4004).
    [Theory]
    [InlineData("public unsafe class Sample", "public async Task<Option<int>> RunAsync")]
    [InlineData("public class Sample", "public unsafe async Task<Option<int>> RunAsync")]
    public async Task NoCodeFixInUnsafeMemberOrType(string classDeclaration, string methodDeclaration)
    {
        var source = Usings + classDeclaration + @"
{
    " + methodDeclaration + @"(Task<Option<int>> input)
    {
        return input[|.Result|];
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoFixAsync(source, null, "CS1998", "CS0227", "CS4004").ConfigureAwait(true);
    }

    // An unsafe context is lexical: it carries into lambdas and local functions nested in it (CS4004).
    [Theory]
    [InlineData("public void Run(Task<Option<int>> input) { unsafe { System.Func<Task<Option<int>>> f = async () => input[|.Result|]; } }")]
    [InlineData("public unsafe void Run(Task<Option<int>> input) { async Task<Option<int>> Local() => input[|.Result|]; }")]
    public async Task NoCodeFixInFunctionNestedInUnsafeContext(string member)
    {
        var source = Usings + @"
public class Sample
{
    " + member + @"
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoFixAsync(source, null, "CS1998", "CS0227", "CS4004", "CS8321", "CS0168", "CS0219").ConfigureAwait(true);
    }

    [Fact]
    public async Task CodeFixAwaitsConfigureAwaitGetAwaiterGetResult()
    {
        const string source = Usings + @"
public class Sample
{
    public async Task<Fin<int>> RunAsync(Task<Fin<int>> input)
    {
        return input.ConfigureAwait(false)[|.GetAwaiter().GetResult()|];
    }
}";

        const string fixedSource = Usings + @"
public class Sample
{
    public async Task<Fin<int>> RunAsync(Task<Fin<int>> input)
    {
        return await input.ConfigureAwait(false);
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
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

    // C# 13 allows ref struct locals in async methods, but not live across an await (CS4007). The compiler
    // reports that while lowering, which the semantic model doesn't run, so the fix has to rule it out itself.
    [Fact]
    public async Task NoCodeFixWhenRefStructIsLiveAcrossTheAwait()
    {
        const string source = @"using System;
" + Usings + @"
public class Sample
{
    public async Task<Fin<int>> RunAsync(Task<Fin<int>> input)
    {
        Span<int> span = stackalloc int[1];
        var result = input[|.Result|];
        span[0] = 1;
        return result;
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoFixAsync(source, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    [Fact]
    public async Task CodeFixAwaitsConfigureAwaitOnValueTaskWithParentheses()
    {
        const string source = Usings + @"
public class Sample
{
    public async Task<bool> RunAsync(ValueTask<Option<int>> input)
    {
        return input.ConfigureAwait(false)[|.GetAwaiter().GetResult()|].IsSome;
    }
}";

        const string fixedSource = Usings + @"
public class Sample
{
    public async Task<bool> RunAsync(ValueTask<Option<int>> input)
    {
        return (await input.ConfigureAwait(false)).IsSome;
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    // A ref local or a ref return can't be kept across an await either (CS9217, CS8178), and like CS4007 the
    // compiler only reports it while emitting.
    [Theory]
    [InlineData("ref var slot = ref _items[0]; slot = input[|.Result|]; System.Console.WriteLine(slot);")]
    [InlineData("ref readonly var first = ref _items[0]; var value = input[|.Result|]; System.Console.WriteLine(first);")]
    [InlineData("Slot() = input[|.Result|];")]
    [InlineData("this[0] = input.ConfigureAwait(false)[|.GetAwaiter().GetResult()|];")]
    [InlineData("Store(ref Slot(), input[|.Result|]);")]
    public async Task NoCodeFixWhenReferenceIsHeldAcrossTheAwait(string statement)
    {
        var source = Usings + @"
public class Sample
{
    private readonly Option<int>[] _items = new Option<int>[1];
    private Option<int> _slot;

    private ref Option<int> Slot() => ref _slot;

    private ref Option<int> this[int index] => ref _items[index];

    private static void Store(ref Option<int> target, Option<int> value) => target = value;

    public async Task RunAsync(Task<Option<int>> input)
    {
        " + statement + @"
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoFixAsync(source, null, "CS1998", "CS0219").ConfigureAwait(true);
    }

    // A ref argument to an array element or field is fine across an await, so the fix is still offered.
    [Fact]
    public async Task CodeFixStillOfferedForRefArgumentToArrayElement()
    {
        const string source = Usings + @"
public class Sample
{
    private readonly Option<int>[] _items = new Option<int>[1];

    private static void Store(ref Option<int> target, Option<int> value) => target = value;

    public async Task RunAsync(Task<Option<int>> input)
    {
        Store(ref _items[0], input[|.Result|]);
    }
}";

        const string fixedSource = Usings + @"
public class Sample
{
    private readonly Option<int>[] _items = new Option<int>[1];

    private static void Store(ref Option<int> target, Option<int> value) => target = value;

    public async Task RunAsync(Task<Option<int>> input)
    {
        Store(ref _items[0], await input);
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    // A foreach over a type whose GetEnumerator returns a ref struct keeps that hidden enumerator alive (CS4007).
    [Fact]
    public async Task NoCodeFixInsideForeachWithRefStructEnumerator()
    {
        const string source = Usings + @"
public class Items
{
    public Enumerator GetEnumerator() => default;

    public ref struct Enumerator
    {
        public int Current => 0;

        public bool MoveNext() => false;
    }
}

public class Sample
{
    public async Task RunAsync(Items items, Task<Option<int>> input)
    {
        foreach (var item in items)
        {
            var value = input.ConfigureAwait(false)[|.GetAwaiter().GetResult()|];
            System.Console.WriteLine(item);
        }
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoFixAsync(source, null, "CS1998", "CS0219").ConfigureAwait(true);
    }

    // Top-level statements have no enclosing method, so the guard scans the whole file. The test project compiles
    // as a library, which reports CS8805 for top-level statements; the code still binds as an async Main.
    [Fact]
    public async Task NoCodeFixInTopLevelStatementsWithSpan()
    {
        const string source = @"using System;
" + Usings + @"
await Task.Yield();
Task<Option<int>> input = Task.FromResult(Option<int>.None);
Span<int> span = stackalloc int[1];
var result = input[|.Result|];
span[0] = 1;
Console.WriteLine(result);
";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoFixAsync(source, null, "CS8805").ConfigureAwait(true);
    }

    // A ref struct inside a nested lambda is never live across the await, so the fix is still offered. The
    // StringBuilder.Append($"…") call checks that an interpolated-string handler doesn't turn the fix off either.
    [Fact]
    public async Task CodeFixStillOfferedWithHandlerAndNestedSpan()
    {
        const string source = @"using System;
using System.Text;
" + Usings + @"
public class Sample
{
    public async Task<int> RunAsync(Task<Option<int>> input, StringBuilder builder)
    {
        builder.Append($""count: {builder.Length}"");
        Func<int> length = () => ""abc"".AsSpan().Length;
        return input[|.Result|].IsSome ? length() : 0;
    }
}";

        const string fixedSource = @"using System;
using System.Text;
" + Usings + @"
public class Sample
{
    public async Task<int> RunAsync(Task<Option<int>> input, StringBuilder builder)
    {
        builder.Append($""count: {builder.Length}"");
        Func<int> length = () => ""abc"".AsSpan().Length;
        return (await input).IsSome ? length() : 0;
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    // With an await in a hole, the compiler doesn't use the interpolated-string handler (checked with a real
    // build: no CS4007), so a blocking call inside a hole still gets the fix, for handler and string targets.
    [Theory]
    [InlineData("builder.Append($\"value: {0}\");")]
    [InlineData("string text = $\"value: {0}\"; builder.Append(text);")]
    public async Task CodeFixOfferedInsideInterpolationHole(string statement)
    {
        var template = "using System.Text;\n" + Usings + @"
public class Sample
{
    public async Task RunAsync(Task<Option<int>> input, StringBuilder builder)
    {
        STATEMENT
    }
}";

        ArgumentNullException.ThrowIfNull(statement);
        var source = template.Replace("STATEMENT", statement.Replace("{0}", "{input[|.Result|]}", StringComparison.Ordinal), StringComparison.Ordinal);
        var fixedSource = template.Replace("STATEMENT", statement.Replace("{0}", "{await input}", StringComparison.Ordinal), StringComparison.Ordinal);

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    private const string ThreadingUsings = "using System;\nusing System.Threading;\n" + Usings;

    private static Task VerifyNoFixAsync(string source) =>
        AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoFixAsync(source, allowedCompilerDiagnostics: "CS1998");

    private static Task VerifyCodeFixAsync(string source, string fixedSource) =>
        AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource, allowedCompilerDiagnostics: "CS1998");

    // BS-FX-002: .Result and .Wait() throw AggregateException; await throws the inner exception.
    [Fact]
    public Task NoCodeFixInsideTryCatchingAggregateException() =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    public async Task<string> RunAsync(Task<Option<int>> input)
    {
        try
        {
            var value = input[|.Result|];
            return ""ok"";
        }
        catch (AggregateException ex)
        {
            return ex.InnerException!.Message;
        }
    }
}");

    [Fact]
    public Task NoCodeFixForWaitInsideTryWhoseFilterReadsInnerException() =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    public async Task<string> RunAsync(Task<Option<int>> input)
    {
        try
        {
            input[|.Wait()|];
            return ""ok"";
        }
        catch (Exception ex) when (ex.InnerException is InvalidOperationException)
        {
            return ""handled"";
        }
    }
}");

    [Fact]
    public Task NoCodeFixInsideTryWhoseCatchTestsForAggregateException() =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    public async Task<string> RunAsync(Task<Option<int>> input)
    {
        try
        {
            var value = input[|.Result|];
            return ""ok"";
        }
        catch (Exception ex)
        {
            return ex is AggregateException ? ""aggregate"" : ""other"";
        }
    }
}");

    // PR #9 review: a typed catch never saw the wrapped exception before the fix and would catch it after.
    [Theory]
    [InlineData("catch (InvalidOperationException ex) { return ex.Message; }")]
    [InlineData("catch (TimeoutException) { return \"timeout\"; }")]
    [InlineData("catch (Exception ex) when (ex.Message.Length > 0) { return \"filtered\"; }")]
    public Task NoCodeFixInsideTryWithTypedOrFilteredCatch(string catchClause) =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    public async Task<string> RunAsync(Task<Option<int>> input)
    {
        try
        {
            var value = input[|.Result|];
            return ""ok"";
        }
        " + catchClause + @"
    }
}");

    // PR #9 review: a catch-all that reads its exception sees the inner exception after the fix, so a type test
    // (or anything else that reads it) can take a different branch.
    [Theory]
    [InlineData("catch (Exception ex) { return ex is TimeoutException ? \"timeout\" : \"other\"; }")]
    [InlineData("catch (Exception ex) { return ex.Message; }")]
    public Task NoCodeFixInsideTryWhoseCatchAllReadsTheException(string catchClause) =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    public async Task<string> RunAsync(Task<Option<int>> input)
    {
        try
        {
            var value = input[|.Result|];
            return ""ok"";
        }
        " + catchClause + @"
    }
}");

    [Theory]
    [InlineData("catch (Exception) { return \"failed\"; }")]
    [InlineData("catch { return \"failed\"; }")]
    public Task CodeFixInsideTryWithCatchAllThatDoesNotLook(string catchClause) =>
        VerifyCodeFixAsync(
            ThreadingUsings + @"
public class Sample
{
    public async Task<string> RunAsync(Task<Option<int>> input)
    {
        try
        {
            var value = input[|.Result|];
            return ""ok"";
        }
        " + catchClause + @"
    }
}",
            ThreadingUsings + @"
public class Sample
{
    public async Task<string> RunAsync(Task<Option<int>> input)
    {
        try
        {
            var value = await input;
            return ""ok"";
        }
        " + catchClause + @"
    }
}");

    [Fact]
    public Task CodeFixForGetResultInsideTryCatchingAggregateException() =>
        VerifyCodeFixAsync(
            ThreadingUsings + @"
public class Sample
{
    public async Task<string> RunAsync(Task<Option<int>> input)
    {
        try
        {
            var value = input[|.GetAwaiter().GetResult()|];
            return ""ok"";
        }
        catch (AggregateException ex)
        {
            return ex.Message;
        }
    }
}",
            ThreadingUsings + @"
public class Sample
{
    public async Task<string> RunAsync(Task<Option<int>> input)
    {
        try
        {
            var value = await input;
            return ""ok"";
        }
        catch (AggregateException ex)
        {
            return ex.Message;
        }
    }
}");

    // BS-FX-003: an await can resume on another thread, and these locks must be released on the thread that took them.
    [Theory]
    [InlineData("Monitor.Enter(Gate);")]
    [InlineData("Monitor.TryEnter(Gate);")]
    [InlineData("bool taken = false; Monitor.Enter(Gate, ref taken);")]
    [InlineData("new Mutex().WaitOne();")]
    [InlineData("new ReaderWriterLockSlim().EnterWriteLock();")]
    [InlineData("new ReaderWriterLockSlim().TryEnterReadLock(10);")]
    [InlineData("new ReaderWriterLock().AcquireReaderLock(10);")]
    [InlineData("bool taken = false; new SpinLock().Enter(ref taken);")]
    public Task NoCodeFixInFunctionThatTakesThreadAffineLock(string takeLock) =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    private static readonly object Gate = new object();

    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        " + takeLock + @"
        var value = input[|.Result|];
        return value.IfNone(0);
    }
}");

    [Fact]
    public Task CodeFixWhenLockIsInNestedLambda() =>
        VerifyCodeFixAsync(
            ThreadingUsings + @"
public class Sample
{
    private static readonly object Gate = new object();

    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        Action take = () => Monitor.Enter(Gate);
        var value = input[|.Result|];
        return value.IfNone(0);
    }
}",
            ThreadingUsings + @"
public class Sample
{
    private static readonly object Gate = new object();

    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        Action take = () => Monitor.Enter(Gate);
        var value = await input;
        return value.IfNone(0);
    }
}");

    // BS-FX-004: await in an expression with a ref conditional is CS8325, reported only at emit.
    [Fact]
    public Task NoCodeFixBesideRefConditional() =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    public async Task<Option<int>> RunAsync(Task<Option<int>> input, bool c)
    {
        Option<int> a = default, b = default;
        (c ? ref a : ref b) = input[|.Result|];
        return a;
    }
}");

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

    // PR #9 review: a Mutex can hide behind a WaitHandle variable, and WaitAll/WaitAny can take one.
    [Theory]
    [InlineData("WaitHandle handle = new Mutex(); handle.WaitOne();")]
    [InlineData("WaitHandle.WaitAll(new WaitHandle[] { new Mutex() });")]
    [InlineData("WaitHandle.WaitAny(new WaitHandle[] { new Mutex() });")]
    public Task NoCodeFixWhenAWaitHandleMayBeAMutex(string takeLock) =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        " + takeLock + @"
        var value = input[|.Result|];
        return value.IfNone(0);
    }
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

    // PR #10 review: GetResult counts only as task.GetAwaiter().GetResult(). An awaiter held in a field or variable
    // is how a custom awaiter forwards to the task's, after the task has finished, and that doesn't block.
    [Fact]
    public Task DoesNotReportGetResultOnAStoredAwaiter() =>
        VerifyNoDiagnosticAsync("using System;\nusing System.Runtime.CompilerServices;\n" + Usings + @"
public readonly struct ForwardingAwaiter : INotifyCompletion
{
    private readonly TaskAwaiter<Option<int>> _inner;

    public ForwardingAwaiter(Task<Option<int>> task) => _inner = task.GetAwaiter();

    public bool IsCompleted => _inner.IsCompleted;

    public Option<int> GetResult() => _inner.GetResult();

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

    // PR #11 review: a custom awaiter's GetResult runs after the task has finished, whichever way it forwards.
    [Fact]
    public Task DoesNotReportGetResultInsideACustomAwaitersGetResult() =>
        VerifyNoDiagnosticAsync("using System;\nusing System.Runtime.CompilerServices;\n" + Usings + @"
public readonly struct TaskForwardingAwaiter : INotifyCompletion
{
    private readonly Task<Option<int>> _task;

    public TaskForwardingAwaiter(Task<Option<int>> task) => _task = task;

    public bool IsCompleted => _task.IsCompleted;

    public Option<int> GetResult() => _task.GetAwaiter().GetResult();

    public void OnCompleted(Action continuation) => _task.GetAwaiter().OnCompleted(continuation);
}");

    // PR #12 review (P1): only the awaiter's own task has finished. Blocking on any other task in its GetResult is
    // reported.
    [Fact]
    public Task ReportsUnrelatedTaskInsideACustomAwaitersGetResult() =>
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
        _task.GetAwaiter().GetResult().IsSome ? _task.GetAwaiter().GetResult() : _fallback()[|.GetAwaiter().GetResult()|];

    public void OnCompleted(Action continuation) => _task.GetAwaiter().OnCompleted(continuation);
}");

    // PR #12 review: the same reasoning covers .Result and .Wait() on the awaiter's own task.
    [Fact]
    public Task DoesNotReportResultOnTheAwaitersOwnTask() =>
        VerifyNoDiagnosticAsync("using System;\nusing System.Runtime.CompilerServices;\n" + Usings + @"
public sealed class ResultAwaiter : INotifyCompletion
{
    private readonly Task<Option<int>> _task;

    public ResultAwaiter(Task<Option<int>> task) => _task = task;

    private Task<Option<int>> Task => _task;

    public bool IsCompleted => _task.IsCompleted;

    public Option<int> GetResult()
    {
        this.Task.Wait();
        return _task.Result;
    }

    public void OnCompleted(Action continuation) => _task.GetAwaiter().OnCompleted(continuation);
}");
}
