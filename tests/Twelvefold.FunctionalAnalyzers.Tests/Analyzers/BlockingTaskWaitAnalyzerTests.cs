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
        return [|input.Result|];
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
        return [|input.Result|];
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
        return [|input.GetAwaiter().GetResult()|];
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
        return [|input.Result|];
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
        [|input.Wait();|]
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
        return [|input.GetAwaiter().GetResult()|];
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
        return [|input.Result|];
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
}
