using System.Diagnostics.CodeAnalysis;
using Twelvefold.FunctionalAnalyzers.Analyzers;
using Twelvefold.FunctionalAnalyzers.CodeFixes;
using Twelvefold.FunctionalAnalyzers.Helpers;
using Twelvefold.FunctionalAnalyzers.Tests.Verifiers;
using Xunit;

namespace Twelvefold.FunctionalAnalyzers.Tests.Analyzers;

[SuppressMessage("Usage", "CA1515:Consider making public types internal", Justification = "xUnit requires public test classes for discovery.")]
[Trait("Category", "Unit")]
public class TestMethodNamingAnalyzerTests
{
    // Minimal stand-ins for the three test frameworks' attributes, so the tests
    // don't need real framework references.
    private const string FrameworkStubs = @"
namespace Xunit
{
    public sealed class FactAttribute : System.Attribute { }
    public sealed class TheoryAttribute : System.Attribute { }
}
namespace NUnit.Framework
{
    public sealed class TestAttribute : System.Attribute { }
    public sealed class TestCaseAttribute : System.Attribute { }
}
namespace Microsoft.VisualStudio.TestTools.UnitTesting
{
    public sealed class TestMethodAttribute : System.Attribute { }
    public sealed class DataTestMethodAttribute : System.Attribute { }
}
";

    private static string TestClass(string attribute, string methodName) => FrameworkStubs + $@"
public class SampleTests
{{
    [{attribute}]
    public void [|{methodName}|]() {{ }}
}}";

    [Fact]
    public void IsOffByDefault()
    {
        Assert.False(DiagnosticDescriptors.TestMethodNaming.IsEnabledByDefault);
        Assert.Equal("Naming", DiagnosticDescriptors.TestMethodNaming.Category);
    }

    [Theory]
    [InlineData("Xunit.Fact")]
    [InlineData("Xunit.Theory")]
    [InlineData("NUnit.Framework.Test")]
    [InlineData("NUnit.Framework.TestCase")]
    [InlineData("Microsoft.VisualStudio.TestTools.UnitTesting.TestMethod")]
    [InlineData("Microsoft.VisualStudio.TestTools.UnitTesting.DataTestMethod")]
    public Task ReportsUnderscoresInTestMethodName(string attribute) =>
        AnalyzerVerifier<TestMethodNamingAnalyzer, TestMethodNamingCodeFixProvider>
            .VerifyDiagnosticAsync(TestClass(attribute, "Parse_EmptyInput_ReturnsNone"));

    [Fact]
    public Task DoesNotReportPascalCaseTestMethod() =>
        AnalyzerVerifier<TestMethodNamingAnalyzer, TestMethodNamingCodeFixProvider>
            .VerifyNoDiagnosticAsync(FrameworkStubs + @"
public class SampleTests
{
    [Xunit.Fact]
    public void ParseEmptyInputReturnsNone() { }
}");

    [Fact]
    public Task DoesNotReportNonTestMethod() =>
        AnalyzerVerifier<TestMethodNamingAnalyzer, TestMethodNamingCodeFixProvider>
            .VerifyNoDiagnosticAsync(FrameworkStubs + @"
public class Sample
{
    public void Helper_Method() { }
}");

    [Fact]
    public Task CodeFixRenamesToPascalCase() =>
        AnalyzerVerifier<TestMethodNamingAnalyzer, TestMethodNamingCodeFixProvider>
            .VerifyCodeFixAsync(
                TestClass("Xunit.Fact", "parse_empty_input_returns_none"),
                FrameworkStubs + @"
public class SampleTests
{
    [Xunit.Fact]
    public void ParseEmptyInputReturnsNone() { }
}");

    // Renaming Adds_Item to AddsItem when AddsItem already exists would declare it twice (CS0111).
    [Fact]
    public Task NoCodeFixWhenNewNameIsTaken() =>
        AnalyzerVerifier<TestMethodNamingAnalyzer, TestMethodNamingCodeFixProvider>
            .VerifyNoFixAsync(FrameworkStubs + @"
public class SampleTests
{
    [Xunit.Fact]
    public void [|Adds_Item|]() { }

    [Xunit.Fact]
    public void AddsItem() { }
}");

    // In a partial class the clash is reported on the later declaration, here in the file the rename doesn't touch.
    [Fact]
    public Task NoCodeFixWhenNewNameIsTakenInAnotherPartialFile() =>
        AnalyzerVerifier<TestMethodNamingAnalyzer, TestMethodNamingCodeFixProvider>
            .VerifyNoFixWithOtherDocumentsAsync(
                FrameworkStubs + @"
public partial class SampleTests
{
    [Xunit.Fact]
    public void [|Adds_Item|]() { }
}",
                @"
public partial class SampleTests
{
    [Xunit.Fact]
    public void AddsItem() { }
}");
}
