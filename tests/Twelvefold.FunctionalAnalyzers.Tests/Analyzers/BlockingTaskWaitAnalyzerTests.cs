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
    // BS2-FX-002: the Mutex constructor takes the lock when initiallyOwned isn't false, and ?. calls WaitOne too.
    [InlineData("using var m = new Mutex(true);")]
    [InlineData("using var m = new Mutex(true, \"name\");")]
    [InlineData("using var m = new Mutex(true, \"name\", out _);")]
    [InlineData("using var m = new Mutex(initiallyOwned: true);")]
    [InlineData("using Mutex m = new(true);")]
    [InlineData("var owned = Gate != null; using var m = new Mutex(owned);")]
    [InlineData("using var m = MutexAcl.Create(true, \"name\", out _, null);")]
    [InlineData("var m = new Mutex(); m?.WaitOne();")]
    [InlineData("WaitHandle handle = new Mutex(); handle?.WaitOne();")]
    // BS2-FX-002: a lock taken in a local function or lambda of the same member is still taken by that member.
    [InlineData("void Acquire() => Monitor.Enter(Gate); Acquire();")]
    [InlineData("Action take = () => Monitor.Enter(Gate); take();")]
    [InlineData("var gate = new Lock(); gate.Enter();")]
    [InlineData("var gate = new Lock(); using (gate.EnterScope()) { }")]
    // PR #13 review: a lock method used as a method group takes the lock when the delegate runs.
    [InlineData("Action enter = new ReaderWriterLockSlim().EnterWriteLock; enter();")]
    [InlineData("Func<bool> take = new Mutex().WaitOne; take();")]
    [InlineData("Action<object> enter = Monitor.Enter; enter(Gate);")]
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

    // Owner call (PR E): a member that releases a thread-bound lock holds it across the blocking call, even when
    // a caller or a callee took it. After an await the release can run on another thread and throw.
    [Theory]
    [InlineData("Monitor.Exit(Gate);")]
    [InlineData("Slim.ExitWriteLock();")]
    [InlineData("Slim.ExitReadLock();")]
    [InlineData("Slim.ExitUpgradeableReadLock();")]
    [InlineData("Legacy.ReleaseWriterLock();")]
    [InlineData("Legacy.ReleaseReaderLock();")]
    [InlineData("Legacy.DowngradeFromWriterLock(ref Cookie);")]
    [InlineData("Owned.ReleaseMutex();")]
    [InlineData("Owned?.ReleaseMutex();")]
    [InlineData("Spin.Exit();")]
    [InlineData("Modern.Exit();")]
    [InlineData("Action exit = Slim.ExitWriteLock; exit();")]
    // #14 review: Wait, Pulse and PulseAll throw SynchronizationLockException unless this thread owns the monitor.
    [InlineData("Monitor.Pulse(Gate);")]
    [InlineData("Monitor.PulseAll(Gate);")]
    [InlineData("Monitor.Wait(Gate);")]
    [InlineData("Monitor.Wait(Gate, 100);")]
    public Task NoCodeFixInMemberThatReleasesThreadAffineLock(string release) =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    private static readonly object Gate = new object();
    private static readonly ReaderWriterLockSlim Slim = new ReaderWriterLockSlim();
    private static readonly ReaderWriterLock Legacy = new ReaderWriterLock();
    private static readonly Mutex Owned = new Mutex();
    private static readonly Lock Modern = new Lock();
    public static SpinLock Spin;
    public static LockCookie Cookie;

    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        try
        {
            return input[|.Result|].IfNone(0);
        }
        finally
        {
            " + release + @"
        }
    }
}");

    // BS2-FX-002: the blocking call is in a local function; the lock is taken by its siblings in the same member.
    [Fact]
    public Task NoCodeFixWhenASiblingLocalFunctionTakesTheLock() =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    private static readonly object Gate = new object();

    public Task<int> Run(Task<Option<int>> input)
    {
        void Acquire() => Monitor.Enter(Gate);
        void Release() => Monitor.Exit(Gate);

        async Task<int> Inner()
        {
            Acquire();
            try
            {
                return input[|.Result|].IfNone(0);
            }
            finally
            {
                Release();
            }
        }

        return Inner();
    }
}");

    // BS2-FX-002: a Mutex declared nullable is still a Mutex.
    [Theory]
    [InlineData("m!.WaitOne();")]
    [InlineData("m?.WaitOne();")]
    [InlineData("if (m != null) { m.WaitOne(); }")]
    public Task NoCodeFixWhenTheMutexIsDeclaredNullable(string takeLock) =>
        VerifyNoFixAsync(ThreadingUsings + @"
#nullable enable
public class Sample
{
    public async Task<int> RunAsync(Task<Option<int>> input, Mutex? m)
    {
        " + takeLock + @"
        var value = input[|.Result|];
        return value.IfNone(0);
    }
}");

    // The compiler warns that the Mutex may be null (CS8602) and types the receiver "Mutex?": still a Mutex.
    [Theory]
    [InlineData("m.WaitOne();")]
    [InlineData("WaitHandle? handle = m; handle.WaitOne();")]
    public Task NoCodeFixWhenTheMutexMayBeNull(string takeLock) =>
        AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>.VerifyNoFixAsync(
            ThreadingUsings + @"
#nullable enable
public class Sample
{
    public async Task<int> RunAsync(Task<Option<int>> input, Mutex? m)
    {
        " + takeLock + @"
        var value = input[|.Result|];
        return value.IfNone(0);
    }
}",
            allowedCompilerDiagnostics: ["CS1998", "CS8602"]);

    // Only an owned Mutex is a lock taken here; creating one isn't.
    [Theory]
    [InlineData("new Mutex()")]
    [InlineData("new Mutex(false)")]
    [InlineData("new Mutex(false, \"name\")")]
    public Task CodeFixWhenTheMutexIsNotInitiallyOwned(string mutex) =>
        VerifyCodeFixAsync(
            ThreadingUsings + @"
public class Sample
{
    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        using var m = " + mutex + @";
        var value = input[|.Result|];
        return value.IfNone(0);
    }
}",
            ThreadingUsings + @"
public class Sample
{
    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        using var m = " + mutex + @";
        var value = await input;
        return value.IfNone(0);
    }
}");

    // The guard reads one member. A lock taken by another member (a callee) isn't seen; the docs say so.
    [Fact]
    public Task CodeFixWhenAnotherMemberTakesTheLock() =>
        VerifyCodeFixAsync(
            ThreadingUsings + @"
public class Sample
{
    private static readonly object Gate = new object();

    private static void Acquire() => Monitor.Enter(Gate);

    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        var value = input[|.Result|];
        return value.IfNone(0);
    }
}",
            ThreadingUsings + @"
public class Sample
{
    private static readonly object Gate = new object();

    private static void Acquire() => Monitor.Enter(Gate);

    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        var value = await input;
        return value.IfNone(0);
    }
}");

    // D7 (BS2-FX-005): after an await the rest of the member can run on another thread, which has its own copy
    // of a [ThreadStatic] field and of a ThreadLocal<T> value.
    [Theory]
    [InlineData("Depth++;")]
    [InlineData("var depth = Depth;")]
    [InlineData("Sample.Depth = 1;")]
    [InlineData("Local.Value++;")]
    [InlineData("var depth = Local.Value;")]
    [InlineData("void Push() => Depth++; Push();")]
    [InlineData("Action push = () => Local.Value++; push();")]
    public Task NoCodeFixInMemberThatTouchesThreadLocalState(string touch) =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    [ThreadStatic]
    public static int Depth;

    private static readonly ThreadLocal<int> Local = new ThreadLocal<int>();

    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        " + touch + @"
        var value = input[|.Result|];
        return value.IfNone(0);
    }
}");

    // AsyncLocal<T> follows the async flow across threads, so it is what the docs point to.
    [Fact]
    public Task CodeFixInMemberThatTouchesAsyncLocalState() =>
        VerifyCodeFixAsync(
            ThreadingUsings + @"
public class Sample
{
    private static readonly AsyncLocal<int> Depth = new AsyncLocal<int>();

    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        Depth.Value++;
        var value = input[|.Result|];
        return value.IfNone(0);
    }
}",
            ThreadingUsings + @"
public class Sample
{
    private static readonly AsyncLocal<int> Depth = new AsyncLocal<int>();

    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        Depth.Value++;
        var value = await input;
        return value.IfNone(0);
    }
}");

    private const string CollectionUsings = "using System;\nusing System.Collections.Generic;\n" + Usings;

    // BS2-FX-001: nothing can wait for an async function that returns void. While it blocks, it finishes before
    // its caller goes on; with an await it returns at the await and the caller goes on without the result.
    [Theory]
    [InlineData("items.ForEach(async x => { total += Load(x)[|.Result|].IfNone(0); });")]
    [InlineData("Action<int> add = async x => { total += Load(x)[|.Result|].IfNone(0); }; items.ForEach(add);")]
    [InlineData("Action<int> add = async x => total += Load(x)[|.Result|].IfNone(0); items.ForEach(add);")]
    [InlineData("Action<int> add = async delegate (int x) { total += Load(x)[|.Result|].IfNone(0); }; items.ForEach(add);")]
    [InlineData("async void Add(int x) { total += Load(x)[|.Result|].IfNone(0); } items.ForEach(Add);")]
    public Task NoCodeFixInAsyncVoidFunction(string statement) =>
        VerifyNoFixAsync(CollectionUsings + @"
public class Sample
{
    private static Task<Option<int>> Load(int x) => Task.FromResult<Option<int>>(x);

    public int Sum(List<int> items)
    {
        var total = 0;
        " + statement + @"
        return total;
    }
}");

    [Fact]
    public Task NoCodeFixInAsyncVoidMethod() =>
        VerifyNoFixAsync(CollectionUsings + @"
public class Sample
{
    private int _total;

    public async void OnLoaded(object sender, EventArgs e, Task<Option<int>> input)
    {
        _total += input[|.Result|].IfNone(0);
    }
}");

    // The caller can wait for a lambda that returns a Task, so the fix stays.
    [Fact]
    public Task CodeFixInAsyncLambdaThatReturnsTask() =>
        VerifyCodeFixAsync(
            CollectionUsings + @"
public class Sample
{
    private static Task<Option<int>> Load(int x) => Task.FromResult<Option<int>>(x);

    public Func<int, Task<int>> Loader() => async x => Load(x)[|.Result|].IfNone(0);
}",
            CollectionUsings + @"
public class Sample
{
    private static Task<Option<int>> Load(int x) => Task.FromResult<Option<int>>(x);

    public Func<int, Task<int>> Loader() => async x => (await Load(x)).IfNone(0);
}");

    // BS2-FX-003 / BS2-RS-001: a directive between the task and the blocking member belongs to another build
    // configuration (or to this one), and the compile check only sees the configuration the fix runs in.
    [Theory]
    [InlineData("")]
    [InlineData("#define BOUNDED\n")]
    public Task NoCodeFixWhenADirectiveSitsInsideTheBlockingCall(string define) =>
        VerifyNoFixAsync(define + ThreadingUsings + @"
public class Sample
{
    public async Task<Option<int>> RunAsync(Task<Option<int>> input)
    {
        return input
#if BOUNDED
            .WaitAsync(TimeSpan.FromMilliseconds(100))
#endif
            [|.Result|];
    }
}");

    [Theory]
    [InlineData("[|.Wait()|]")]
    [InlineData("[|.GetAwaiter().GetResult()|]")]
    public Task NoCodeFixWhenADirectiveSitsBeforeWaitOrGetResult(string blocking) =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    public async Task RunAsync(Task<Option<int>> input)
    {
        input
#if BOUNDED
            .WaitAsync(TimeSpan.FromMilliseconds(100))
#endif
            " + blocking + @";
    }
}");

    // The same rule for a directive anywhere in the replaced call: the fix doesn't move code that holds one.
    [Fact]
    public Task NoCodeFixWhenADirectiveSitsInsideTheTaskExpression() =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    private static Task<Option<int>> Load(int x) => Task.FromResult<Option<int>>(x);

    public async Task<Option<int>> RunAsync()
    {
        return Load(
#if BOUNDED
            1
#else
            2
#endif
            )[|.Result|];
    }
}");

    // A directive before the statement isn't part of the call, and the fix leaves it where it is.
    [Fact]
    public Task CodeFixKeepsDirectivesBeforeTheStatement() =>
        VerifyCodeFixAsync(
            ThreadingUsings + @"
public class Sample
{
    public static int Count;

    public async Task RunAsync(Task<Option<int>> input)
    {
#pragma warning disable CS0168
        input[|.Wait()|];
#pragma warning restore CS0168
    }
}",
            ThreadingUsings + @"
public class Sample
{
    public static int Count;

    public async Task RunAsync(Task<Option<int>> input)
    {
#pragma warning disable CS0168
        await input;
#pragma warning restore CS0168
    }
}");

    // BS2-FX-003: comments between the task and the blocking member survive. Only the member goes.
    [Fact]
    public Task CodeFixKeepsInlineCommentBetweenTaskAndBlockingMember() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public async Task<Option<int>> RunAsync(Task<Option<int>> input)
    {
        var value = input /* started by the caller */ [|.GetAwaiter().GetResult()|];
        return value;
    }
}",
            Usings + @"
public class Sample
{
    public async Task<Option<int>> RunAsync(Task<Option<int>> input)
    {
        var value = await input /* started by the caller */;
        return value;
    }
}");

    [Fact]
    public Task CodeFixKeepsLineCommentBetweenTaskAndBlockingMember() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public async Task<Option<int>> RunAsync(Task<Option<int>> input)
    {
        var value = input // started by the caller
            [|.Result|]; // block
        return value;
    }
}",
            Usings + @"
public class Sample
{
    public async Task<Option<int>> RunAsync(Task<Option<int>> input)
    {
        var value = await input // started by the caller
            ; // block
        return value;
    }
}");

    [Fact]
    public Task CodeFixKeepsCommentsInsideParenthesizedAwait() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public async Task<bool> RunAsync(Task<Option<int>> input)
    {
        return input /* started by the caller */ [|.Result|] /* done */ .IsSome;
    }
}",
            Usings + @"
public class Sample
{
    public async Task<bool> RunAsync(Task<Option<int>> input)
    {
        return (await input /* started by the caller */) /* done */ .IsSome;
    }
}");

    // A task spread over several lines keeps its own layout and comments.
    [Fact]
    public Task CodeFixKeepsTheTaskExpressionAsWritten() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    private static Task<Option<int>> Load(int first, int second) => Task.FromResult<Option<int>>(first + second);

    public async Task<Option<int>> RunAsync()
    {
        return Load(
            1, // first
            2)
            [|.Result|];
    }
}",
            Usings + @"
public class Sample
{
    private static Task<Option<int>> Load(int first, int second) => Task.FromResult<Option<int>>(first + second);

    public async Task<Option<int>> RunAsync()
    {
        return await Load(
            1, // first
            2);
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

    // BS3-FX-009 reverses a pin from the #14 review ("asking whether the lock is held needs no owner, so it
    // doesn't turn the fix off"). The question doesn't throw, but a member that asks it runs under a lock its
    // caller holds, like one that releases it, and where the question stands isn't worked out: before the
    // blocking call (here) the answer is the same after the fix, behind it the answer changes.
    [Fact]
    public Task NoCodeFixInMemberThatAsksAboutTheLockBeforeTheCall() =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    private static readonly object Gate = new object();

    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        var held = Monitor.IsEntered(Gate);
        return input[|.Result|].IfNone(held ? 1 : 0);
    }
}");

    // BS2-UX-002: ValueTask<T>.Result throws the task's own exception, as await does, so a typed catch sees the
    // same exception before and after the fix. Only Task wraps it in AggregateException.
    [Theory]
    [InlineData("catch (TimeoutException) { return \"timeout\"; }")]
    [InlineData("catch (Exception ex) { return ex.Message; }")]
    [InlineData("catch (AggregateException) { return \"aggregate\"; }")]
    // #15 review: offered here too. See ResultOnAnUnfinishedSourceBackedValueTaskThrowsInsteadOfBlocking.
    [InlineData("catch (InvalidOperationException) { return \"not finished\"; }")]
    public Task CodeFixForValueTaskResultInsideTryWithTypedCatch(string catchClause) =>
        VerifyCodeFixAsync(
            ThreadingUsings + @"
public class Sample
{
    public async Task<string> RunAsync(ValueTask<Option<int>> input)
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
    public async Task<string> RunAsync(ValueTask<Option<int>> input)
    {
        try
        {
            var value = await input;
            return ""ok"";
        }
        " + catchClause + @"
    }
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

    // The fix on a type parameter: await finds GetAwaiter through the same constraint.
    [Fact]
    public Task CodeFixAwaitsTypeParameterConstrainedToLanguageExtTask() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public async Task RunAsync<T>(T input) where T : Task<Option<int>>
    {
        input[|.Wait()|];
    }
}",
            Usings + @"
public class Sample
{
    public async Task RunAsync<T>(T input) where T : Task<Option<int>>
    {
        await input;
    }
}");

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

    // BS2-UX-003: forms the rule reports and the fix leaves to a rewrite by hand; the docs list them.
    [Theory]
    [InlineData("return input is { [|Result|].IsSome: true } ? 1 : 0;")]
    [InlineData("var awaiter = input.GetAwaiter(); return awaiter[|.GetResult()|].IfNone(0);")]
    [InlineData("return (input.GetAwaiter())[|.GetResult()|].IfNone(0);")]
    public Task NoCodeFixForPatternsAndAwaitersHeldElsewhere(string body) =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        await Task.Yield();
        " + body + @"
    }
}");

    // No receiver is written, so there is nothing to put await in front of.
    [Fact]
    public Task NoCodeFixForImplicitThisInsideTaskSubclass() =>
        VerifyNoFixAsync(Usings + @"
public class LoadTask : Task<Option<int>>
{
    public LoadTask() : base(() => Option<int>.None) { }

    public async Task<Option<int>> ReadAsync()
    {
        await Task.Yield();
        return [|Result|];
    }
}");

    // ---- Break-squad run 3, PR G: guards that keep the fix from changing what the program does ----

    // BS3-FX-002: the lock statement is the usual way to take a monitor. The compiler rejects an await written
    // inside its body, but not one in a local function or lambda that runs under it. After the fix the rest of
    // the local function runs on another thread and waits for the lock its caller still holds.
    [Fact]
    public Task NoCodeFixInLocalFunctionThatRunsUnderALockStatement() =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    private static readonly object Gate = new object();
    private static int _value;

    private static Task<Option<int>> Load() => Task.FromResult<Option<int>>(42);

    public static async Task<string> Update()
    {
        async Task<int> LoadAndStore()
        {
            var value = Load()[|.Result|].IfNone(0);
            lock (Gate) { _value = value; }
            return value;
        }

        lock (Gate)
        {
            return ""stored "" + LoadAndStore().GetAwaiter().GetResult();
        }
    }
}");

    // The whole member is read, as for Monitor.Enter: which function runs under which lock isn't worked out.
    [Theory]
    [InlineData("lock (Gate) { Count++; }")]
    [InlineData("lock (Modern) { Count++; }")]
    [InlineData("Action bump = () => { lock (Gate) { Count++; } }; bump();")]
    [InlineData("void Bump() { lock (Gate) { Count++; } } Bump();")]
    public Task NoCodeFixInMemberWithALockStatement(string statement) =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    private static readonly object Gate = new object();
    private static readonly Lock Modern = new Lock();
    public static int Count;

    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        " + statement + @"
        var value = input[|.Result|];
        return value.IfNone(0);
    }
}");

    // BS3-FX-009: a member that asks whether this thread holds a lock runs under that lock, taken by a caller.
    // After an await the question is asked on another thread and the answer is no.
    [Theory]
    [InlineData("if (!Monitor.IsEntered(Gate)) return 0;")]
    [InlineData("if (!Slim.IsWriteLockHeld) return 0;")]
    [InlineData("if (!Slim.IsReadLockHeld) return 0;")]
    [InlineData("if (!Slim.IsUpgradeableReadLockHeld) return 0;")]
    [InlineData("if (!Legacy.IsWriterLockHeld) return 0;")]
    [InlineData("if (!Legacy.IsReaderLockHeld) return 0;")]
    [InlineData("if (!Modern.IsHeldByCurrentThread) return 0;")]
    [InlineData("if (!Spin.IsHeldByCurrentThread) return 0;")]
    public Task NoCodeFixInMemberThatAsksWhetherAThreadAffineLockIsHeld(string assertion) =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    private static readonly object Gate = new object();
    private static readonly ReaderWriterLockSlim Slim = new ReaderWriterLockSlim();
    private static readonly ReaderWriterLock Legacy = new ReaderWriterLock();
    private static readonly Lock Modern = new Lock();
    public static SpinLock Spin = new SpinLock(enableThreadOwnerTracking: true);

    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        var value = input[|.Result|];
        " + assertion + @"
        return value.IfNone(0);
    }
}");

    private const string TransactionUsings = "using System.Transactions;\n" + ThreadingUsings;

    // BS3-FX-001 (owner call D11): a TransactionScope that doesn't flow, and ExecutionContext.SuppressFlow(), must
    // be disposed on the thread that created them. After an await the dispose can run on another thread and
    // throws InvalidOperationException.
    [Theory]
    [InlineData("using var scope = new TransactionScope();")]
    [InlineData("using var scope = new TransactionScope(TransactionScopeOption.Required);")]
    [InlineData("using TransactionScope scope = new(TransactionScopeOption.Required, TimeSpan.FromSeconds(30));")]
    [InlineData("using var scope = new TransactionScope(TransactionScopeAsyncFlowOption.Suppress);")]
    [InlineData("var flows = TransactionScopeAsyncFlowOption.Enabled; using var scope = new TransactionScope(flows);")]
    [InlineData("using var flow = ExecutionContext.SuppressFlow();")]
    [InlineData("var flow = ExecutionContext.SuppressFlow(); flow.Undo();")]
    [InlineData("Func<AsyncFlowControl> suppress = ExecutionContext.SuppressFlow; using var flow = suppress();")]
    public Task NoCodeFixInMemberWithAScopeBoundToItsThread(string scope) =>
        VerifyNoFixAsync(TransactionUsings + @"
public class Sample
{
    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        " + scope + @"
        var value = input[|.Result|];
        return value.IfNone(0);
    }
}");

    // #17 review: ending a suppressed flow counts on its own, like releasing a lock. A caller may have suppressed
    // it, and after an await the member would end it on another thread.
    [Theory]
    [InlineData("flow.Undo();")]
    [InlineData("flow.Dispose();")]
    [InlineData("ExecutionContext.RestoreFlow();")]
    [InlineData("Action restore = ExecutionContext.RestoreFlow; restore();")]
    public Task NoCodeFixInMemberThatEndsASuppressedFlow(string end) =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    public async Task<int> RunAsync(Task<Option<int>> input, AsyncFlowControl flow)
    {
        var value = input[|.Result|];
        " + end + @"
        return value.IfNone(0);
    }
}");

    // A scope created with TransactionScopeAsyncFlowOption.Enabled follows the async flow and can be disposed
    // after an await.
    [Theory]
    [InlineData("new TransactionScope(TransactionScopeAsyncFlowOption.Enabled)")]
    [InlineData("new TransactionScope(TransactionScopeOption.Required, TransactionScopeAsyncFlowOption.Enabled)")]
    [InlineData("new TransactionScope(TransactionScopeOption.Required, asyncFlowOption: TransactionScopeAsyncFlowOption.Enabled)")]
    public Task CodeFixInMemberWithATransactionScopeThatFlows(string creation)
    {
        static string Source(string creation, string read) => TransactionUsings + @"
public class Sample
{
    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        using var scope = " + creation + @";
        var value = " + read + @";
        scope.Complete();
        return value.IfNone(0);
    }
}";

        return VerifyCodeFixAsync(Source(creation, "input[|.Result|]"), Source(creation, "await input"));
    }

    // BS3-FX-003 (owner call D9): the callee hands back a Task<Task> and drops the lambda's own task. While the
    // lambda blocks it finishes before the outer task does; with an await the caller goes on before the rest.
    [Theory]
    [InlineData("await Task.Factory.StartNew(async () => { total += Load(1)[|.Result|].IfNone(0); });")]
    [InlineData("await Task.Factory.StartNew(async delegate { total += Load(1)[|.Result|].IfNone(0); });")]
    [InlineData("await Task.Factory.StartNew((Func<Task>)(async () => { total += Load(1)[|.Result|].IfNone(0); }));")]
    [InlineData("await Task.Factory.StartNew(async () => Load(1)[|.Result|].IfNone(0));")]
    [InlineData("await Task.CompletedTask.ContinueWith(async _ => { total += Load(2)[|.Result|].IfNone(0); });")]
    [InlineData("var started = new Task<Task>(async () => { total += Load(1)[|.Result|].IfNone(0); }); started.Start(); await started;")]
    // #17 review: the lambda reaches the call through a conditional, a coalesce or a switch expression.
    [InlineData("await Task.Factory.StartNew(total > 0 ? async () => { total += Load(1)[|.Result|].IfNone(0); } : async () => { total += 1; });")]
    [InlineData("Func<Task> other = null; await Task.Factory.StartNew(other ?? (async () => { total += Load(1)[|.Result|].IfNone(0); }));")]
    [InlineData("await Task.Factory.StartNew(total switch { 0 => (Func<Task>)(async () => { total += Load(1)[|.Result|].IfNone(0); }), _ => async () => { total += 1; } });")]
    public Task NoCodeFixInAsyncLambdaWhoseTaskTheCalleeDrops(string statement) =>
        VerifyNoFixAsync(LinqUsings + @"
public class Sample
{
    private static Task<Option<int>> Load(int x) => Task.FromResult<Option<int>>(x);

    public async Task<int> SumAsync()
    {
        var total = 0;
        " + statement + @"
        return total;
    }
}");

    private const string LinqUsings = "using System.Linq;\n" + CollectionUsings;

    // #17 review: only TaskExtensions.Unwrap hands the inner task on. Another method of that name says nothing.
    [Fact]
    public Task NoCodeFixWhenAnotherMethodNamedUnwrapFollowsTheCall() =>
        VerifyNoFixAsync(LinqUsings + @"
public static class Tasks
{
    public static Task Unwrap(this Task<Task> task, bool log) => task;
}

public class Sample
{
    private static Task<Option<int>> Load(int x) => Task.FromResult<Option<int>>(x);

    public async Task<int> SumAsync()
    {
        var total = 0;
        await Task.Factory.StartNew(async () => { total += Load(1)[|.Result|].IfNone(0); }).Unwrap(false);
        return total;
    }
}");

    // Task.Run unwraps the lambda's task, Unwrap() hands it on (however it is written), a second await waits for
    // it, and Task.WhenAll waits for each one.
    [Theory]
    [InlineData(
        "await (Task.Factory.StartNew(async () => { total += Load(1)[|.Result|].IfNone(0); })).Unwrap();",
        "await (Task.Factory.StartNew(async () => { total += (await Load(1)).IfNone(0); })).Unwrap();")]
    [InlineData(
        "await System.Threading.Tasks.TaskExtensions.Unwrap(Task.Factory.StartNew(async () => { total += Load(1)[|.Result|].IfNone(0); }));",
        "await System.Threading.Tasks.TaskExtensions.Unwrap(Task.Factory.StartNew(async () => { total += (await Load(1)).IfNone(0); }));")]
    [InlineData(
        "await await Task.Factory.StartNew(async () => { total += Load(1)[|.Result|].IfNone(0); });",
        "await await Task.Factory.StartNew(async () => { total += (await Load(1)).IfNone(0); });")]
    [InlineData(
        "await Task.Run(async () => { total += Load(1)[|.Result|].IfNone(0); });",
        "await Task.Run(async () => { total += (await Load(1)).IfNone(0); });")]
    [InlineData(
        "await Task.Factory.StartNew(async () => { total += Load(1)[|.Result|].IfNone(0); }).Unwrap();",
        "await Task.Factory.StartNew(async () => { total += (await Load(1)).IfNone(0); }).Unwrap();")]
    [InlineData(
        "await Task.WhenAll(new[] { 1, 2 }.Select(async x => { total += Load(x)[|.Result|].IfNone(0); }));",
        "await Task.WhenAll(new[] { 1, 2 }.Select(async x => { total += (await Load(x)).IfNone(0); }));")]
    public Task CodeFixInAsyncLambdaWhoseTaskIsAwaited(string statement, string fixedStatement)
    {
        static string Source(string statement) => LinqUsings + @"
public class Sample
{
    private static Task<Option<int>> Load(int x) => Task.FromResult<Option<int>>(x);

    public async Task<int> SumAsync()
    {
        var total = 0;
        " + statement + @"
        return total;
    }
}";

        return VerifyCodeFixAsync(Source(statement), Source(fixedStatement));
    }

    // BS3-FX-004: [field: ThreadStatic] puts the attribute on an auto-property's backing field, and Thread's data
    // slots are per-thread storage as well.
    [Theory]
    [InlineData("Depth++;")]
    [InlineData("var depth = Depth;")]
    [InlineData("Sample.Depth = 1;")]
    [InlineData("Thread.SetData(Slot, 1);")]
    [InlineData("var data = Thread.GetData(Slot);")]
    public Task NoCodeFixInMemberThatTouchesAThreadStaticAutoPropertyOrDataSlot(string touch) =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    [field: ThreadStatic]
    public static int Depth { get; set; }

    private static readonly LocalDataStoreSlot Slot = Thread.AllocateDataSlot();

    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        " + touch + @"
        var value = input[|.Result|];
        return value.IfNone(0);
    }
}");

    [Fact]
    public Task CodeFixInMemberThatTouchesAPlainStaticAutoProperty() =>
        VerifyCodeFixAsync(
            ThreadingUsings + @"
public class Sample
{
    public static int Depth { get; set; }

    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        Depth++;
        var value = input[|.Result|];
        return value.IfNone(0);
    }
}",
            ThreadingUsings + @"
public class Sample
{
    public static int Depth { get; set; }

    public async Task<int> RunAsync(Task<Option<int>> input)
    {
        Depth++;
        var value = await input;
        return value.IfNone(0);
    }
}");

    // BS3-FX-005: two more things that can't be kept across an await and that the compiler only reports while
    // emitting (CS8178, CS4007), where the compile check can't see them.
    [Fact]
    public Task NoCodeFixNextToAnInlineArrayElement() =>
        VerifyNoFixAsync("using System.Runtime.CompilerServices;\n" + Usings + @"
[InlineArray(4)]
public struct Counters
{
    private int _first;
}

public class Sample
{
    public async Task<int> TallyAsync(Task<Option<int>> input)
    {
        var counters = new Counters();
        counters[1] += input[|.Result|].IfNone(0);
        return counters[1];
    }
}");

    [Fact]
    public Task NoCodeFixNextToALocalOfATypeParameterThatAllowsRefStruct() =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    private static T Make<T>() where T : allows ref struct => default!;

    private static void Use<T>(T value) where T : allows ref struct { }

    public async Task<int> RunAsync<T>(Task<Option<int>> input) where T : allows ref struct
    {
        var scratch = Make<T>();
        var loaded = input[|.Result|];
        Use(scratch);
        return loaded.IfNone(0);
    }
}");

    // BS3-RS-001 (owner call D10): the guards read the code of the configuration the fix runs in. A catch or a
    // lock inside an inactive #if branch isn't code there, so a member with a conditional directive can't be judged.
    [Fact]
    public Task NoCodeFixWhenACatchSitsInAnInactiveBranch() =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    public async Task<string> RunAsync(Task<Option<int>> input)
    {
        try
        {
            var value = input[|.Result|];
            return value.ToString();
        }
#if RETRY
        catch (AggregateException ex) when (ex.InnerException is TimeoutException)
        {
            return ""timed out, retry scheduled"";
        }
#endif
        catch (Exception)
        {
            return ""failed for good"";
        }
    }
}");

    [Fact]
    public Task NoCodeFixWhenALockSitsInAnInactiveBranch() =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    private static readonly object Gate = new object();

    public async Task<int> RunAsync(Task<Option<int>> input)
    {
#if SERIALIZED
        Monitor.Enter(Gate);
#endif
        try
        {
            return input[|.Result|].IfNone(0);
        }
        finally
        {
#if SERIALIZED
            Monitor.Exit(Gate);
#endif
        }
    }
}");

    // The accepted cost: a conditional directive anywhere in the member turns the fix off, also one that has
    // nothing to do with the blocking call, and one in a local function.
    [Theory]
    [InlineData("#if AUDIT\n        Count++;\n#endif")]
    [InlineData("#if DEBUG\n        Count++;\n#else\n        Count--;\n#endif")]
    [InlineData("void Audit()\n        {\n#if AUDIT\n            Count++;\n#endif\n        }\n\n        Audit();")]
    public Task NoCodeFixInMemberWithAConditionalDirective(string code) =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    public static int Count;

    public async Task RunAsync(Task<Option<int>> input)
    {
        " + code + @"
        input[|.Wait()|];
    }
}");

    // Other members aren't read, so their directives don't count, and neither does one in front of this member.
    [Fact]
    public Task CodeFixNextToMembersWithConditionalDirectives() =>
        VerifyCodeFixAsync(
            ThreadingUsings + @"
public class Sample
{
    public static int Count;

    public void Audit()
    {
#if AUDIT
        Count++;
#endif
    }

#if AUDIT
    public void Extra() { }
#endif

    public async Task<Option<int>> RunAsync(Task<Option<int>> input)
    {
        return input[|.Result|];
    }

#if AUDIT
    public void More() { }
#endif
}",
            ThreadingUsings + @"
public class Sample
{
    public static int Count;

    public void Audit()
    {
#if AUDIT
        Count++;
#endif
    }

#if AUDIT
    public void Extra() { }
#endif

    public async Task<Option<int>> RunAsync(Task<Option<int>> input)
    {
        return await input;
    }

#if AUDIT
    public void More() { }
#endif
}");

    // BS3-RS-003 (owner call D10): a directive directly behind the blocking call. An inactive block there
    // continues the expression being rewritten, and await binds looser than the member access it would get.
    [Theory]
    [InlineData("")]
    [InlineData("#define FLATTEN\n")]
    public Task NoCodeFixWhenAConditionalBlockFollowsTheBlockingCall(string define) =>
        VerifyNoFixAsync(define + ThreadingUsings + @"
public class Sample
{
    public async Task<object> RunAsync(Task<Option<int>> input)
    {
        var value = input[|.Result|]
#if FLATTEN
            .IfNone(0)
#endif
            ;
        return value;
    }
}");

    // Any directive there, not only a conditional one: the same rule as for a directive inside the call.
    [Fact]
    public Task NoCodeFixWhenADirectiveFollowsTheBlockingCall() =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    public async Task<Option<int>> RunAsync(Task<Option<int>> input)
    {
        var value = input[|.Result|]
#pragma warning disable CS0168
            ;
#pragma warning restore CS0168
        return value;
    }
}");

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

    // #17 review round 2: top-level statements have no closing brace, so a block that is switched off behind them
    // hangs on whatever comes next (a type, or the end of the file). The whole file counts there.
    [Theory]
    [InlineData("#if AUDIT\nConsole.WriteLine(1);\n#endif\n", "")]
    [InlineData("", "#if AUDIT\nConsole.WriteLine(2);\n#endif\n")]
    [InlineData("", "#if AUDIT\nConsole.WriteLine(2);\n#endif\npublic static class Extra { }\n")]
    [InlineData("", "public static class Extra\n{\n#if AUDIT\n    public static int Count;\n#endif\n}\n")]
    public Task NoCodeFixInTopLevelStatementsOfAFileWithAConditionalDirective(string before, string after) =>
        AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>.VerifyNoFixAsync(
            "using System;\n" + Usings + before + @"await Task.Yield();
Task<Option<int>> input = Task.FromResult(Option<int>.None);
var result = input[|.Result|];
Console.WriteLine(result);
" + after,
            null,
            "CS8805");

    [Fact]
    public Task CodeFixInTopLevelStatementsOfAFileWithOtherDirectives()
    {
        static string Source(string read) => "using System;\n" + Usings + @"#pragma warning disable CS0168
await Task.Yield();
Task<Option<int>> input = Task.FromResult(Option<int>.None);
#region read
var result = " + read + @";
#endregion
Console.WriteLine(result);

public static class Extra { }
";

        return AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>.VerifyCodeFixAsync(
            Source("input[|.Result|]"), Source("await input"), allowedCompilerDiagnostics: "CS8805");
    }

    // ---- Break-squad run 3, PR H: fix quality ----

    // BS3-FX-006 (owner call D12): dotnet format starts Fix All from the first diagnostic it finds. When that one
    // has no fix (here: a synchronous member) it asks without a key, and the batch fixer then finds nothing to
    // fix in the whole solution. This fix has one kind, so a request without a key means that kind.
    [Fact]
    public async Task FixAllWithoutAKeyFixesWhatHasAFix()
    {
        static string Source(string read) => Usings + @"
public class Sample
{
    public Option<int> Get(Task<Option<int>> task) => task.Result;

    public async Task<Option<int>> GetAsync(Task<Option<int>> task)
    {
        await Task.Yield();
        return " + read + @";
    }
}";

        var changed = await FixAllVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .FixAllWithoutKeyAsync(Source("task.Result")).ConfigureAwait(true);

        Assert.Equal(Source("await task"), changed);
    }

    private static string Crlf(string source) => source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);

    // BS3-RS-004: applied the way a host applies it (with its clean-up pass), the fix changes the blocking call
    // and nothing else. Parentheses made with default tokens let the host re-indent the continuation line and
    // rewrite its line ending.
    [Fact]
    public Task AppliedFixLeavesTheContinuationLineAlone() =>
        FixAllVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>.VerifyAppliedFixAsync(
            Crlf(Usings + @"
public class Sample
{
	public async Task<bool> RunAsync(Task<Option<int>> input)
	{
		var found = input.Result
			.IsSome;
		return found;
	}
}"),
            Crlf(Usings + @"
public class Sample
{
	public async Task<bool> RunAsync(Task<Option<int>> input)
	{
		var found = (await input)
			.IsSome;
		return found;
	}
}"));

    // BS3-RS-006: /** */ and /// are comments too (documentation-comment trivia when the parser reads doc
    // comments), and stay behind the task like // and /* */.
    [Fact]
    public Task CodeFixKeepsDocStyleCommentBetweenTaskAndBlockingMember() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public async Task<Option<int>> RunAsync(Task<Option<int>> input)
    {
        var first = input /** already started by the caller */ [|.Result|];
        return first;
    }
}",
            Usings + @"
public class Sample
{
    public async Task<Option<int>> RunAsync(Task<Option<int>> input)
    {
        var first = await input /** already started by the caller */;
        return first;
    }
}");

    // BS3-FX-011: "async () => task.Wait()" is a Func<Task>; "async () => await task" has a value and is a
    // Func<Task<T>>, so another overload can bind or a var gets another type. A block body has no value either way.
    [Theory]
    [InlineData("Func<Task> work = async () => input[|.Wait()|];")]
    [InlineData("var work = async () => input[|.Wait()|];")]
    public Task NoCodeFixWhenWaitIsTheWholeBodyOfAnExpressionLambda(string statement) =>
        VerifyNoFixAsync(ThreadingUsings + @"
public class Sample
{
    public void Run(Task<Option<int>> input)
    {
        " + statement + @"
    }
}");

    [Fact]
    public Task CodeFixWhenWaitIsAStatementInABlockLambda() =>
        VerifyCodeFixAsync(
            ThreadingUsings + @"
public class Sample
{
    public void Run(Task<Option<int>> input)
    {
        Func<Task> work = async () => { input[|.Wait()|]; };
    }
}",
            ThreadingUsings + @"
public class Sample
{
    public void Run(Task<Option<int>> input)
    {
        Func<Task> work = async () => { await input; };
    }
}");

    // BS3-UX-005: top-level statements have no async keyword to add. The program becomes async with its first
    // await, so the fix is offered there without one already in the file.
    [Fact]
    public Task CodeFixInTopLevelStatementsWithoutAnAwait()
    {
        static string Source(string read) => "using System;\n" + Usings + @"Task<Option<int>> input = Task.FromResult(Option<int>.None);
var result = " + read + @";
Console.WriteLine(result);
";

        return AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>.VerifyCodeFixAsync(
            Source("input[|.Result|]"), Source("await input"), allowedCompilerDiagnostics: "CS8805");
    }

    // A synchronous lambda or local function in top-level statements is still a synchronous function.
    [Theory]
    [InlineData("Func<Option<int>> read = () => input[|.Result|];")]
    [InlineData("Option<int> Read() => input[|.Result|];\nConsole.WriteLine(Read());")]
    public Task NoCodeFixInSynchronousFunctionInsideTopLevelStatements(string statement) =>
        AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>.VerifyNoFixAsync(
            "using System;\n" + Usings + @"Task<Option<int>> input = Task.FromResult(Option<int>.None);
" + statement + "\n",
            null,
            "CS8805");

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
}
