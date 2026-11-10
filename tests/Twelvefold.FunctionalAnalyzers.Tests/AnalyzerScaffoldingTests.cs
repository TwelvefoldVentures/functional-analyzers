using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace Twelvefold.FunctionalAnalyzers.Tests;

[SuppressMessage("Usage", "CA1515:Consider making public types internal", Justification = "xUnit requires public test classes for discovery.")]
[Trait("Category", "Unit")]
public class AnalyzerScaffoldingTests
{
    [Fact]
    public Task Placeholder()
    {
        Assert.True(true);
        return Task.CompletedTask;
    }
}
