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
    [Fact]
    public async Task ReportsOnTaskResultAccess()
    {
        const string source = @"using System.Threading.Tasks;

public class Sample
{
    public async Task<int> RunAsync(Task<int> input)
    {
        return [|input.Result|];
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyDiagnosticAsync(source, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    [Fact]
    public async Task CodeFixReplacesResultWithAwait()
    {
        const string source = @"using System.Threading.Tasks;

public class Sample
{
    public async Task<int> RunAsync(Task<int> input)
    {
        return [|input.Result|];
    }
}";

        const string fixedSource = @"using System.Threading.Tasks;

public class Sample
{
    public async Task<int> RunAsync(Task<int> input)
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
        const string source = @"using System.Threading.Tasks;

public class Sample
{
    public async Task RunAsync(Task<int> input)
    {
        [|input.Wait();|]
    }
}";

        const string fixedSource = @"using System.Threading.Tasks;

public class Sample
{
    public async Task RunAsync(Task<int> input)
    {
        await input;
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource, allowedCompilerDiagnostics: "CS1998").ConfigureAwait(true);
    }

    [Fact]
    public async Task DoesNotReportWhenUsingAwait()
    {
        const string source = @"using System.Threading.Tasks;

public class Sample
{
    public async Task<int> RunAsync(Task<int> input)
    {
        return await input;
    }
}";

        await AnalyzerVerifier<BlockingTaskWaitAnalyzer, BlockingTaskWaitCodeFixProvider>
            .VerifyNoDiagnosticAsync(source).ConfigureAwait(true);
    }
}
