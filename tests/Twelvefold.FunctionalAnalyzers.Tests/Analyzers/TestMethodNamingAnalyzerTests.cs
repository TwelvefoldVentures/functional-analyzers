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
    public class FactAttribute : System.Attribute { }
    public class TheoryAttribute : FactAttribute { }
}
namespace NUnit.Framework
{
    public sealed class TestAttribute : System.Attribute { }
    public sealed class TestCaseAttribute : System.Attribute { public TestCaseAttribute(params object[] arguments) { } }
    public sealed class TestCaseAttribute<T> : System.Attribute { public TestCaseAttribute(params object[] arguments) { } }
    public class TestCaseSourceAttribute : System.Attribute { public TestCaseSourceAttribute(string sourceName) { } }
    public class TheoryAttribute : System.Attribute { }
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
    [InlineData("NUnit.Framework.TestCaseSource(\"Cases\")")]
    [InlineData("NUnit.Framework.Theory")]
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

    // BS-FX-005 / BS-RS-003: a leading digit isn't a valid identifier. BS-FX-006 / BS-RS-002: a name made only of
    // underscores has no new name, and the provider threw ArgumentException (VS disables a provider that throws).
    [Theory]
    [InlineData("_404_ReturnsNotFound")]
    [InlineData("_1")]
    [InlineData("_")]
    [InlineData("__")]
    public Task NoCodeFixWhenNewNameIsNotAnIdentifier(string methodName) =>
        AnalyzerVerifier<TestMethodNamingAnalyzer, TestMethodNamingCodeFixProvider>
            .VerifyNoFixAsync(TestClass("Xunit.Fact", methodName));

    // BS-FX-015: the @ prefix isn't part of the name.
    [Theory]
    [InlineData("@class_name", "ClassName")]
    [InlineData("@this_", "This")]
    public Task CodeFixConvertsEscapedName(string methodName, string expected) =>
        AnalyzerVerifier<TestMethodNamingAnalyzer, TestMethodNamingCodeFixProvider>
            .VerifyCodeFixAsync(
                TestClass("Xunit.Fact", methodName),
                FrameworkStubs + $@"
public class SampleTests
{{
    [Xunit.Fact]
    public void {expected}() {{ }}
}}");

    // BS-FN-008: NUnit's generic TestCase<T>.
    [Fact]
    public Task ReportsGenericTestCase() =>
        AnalyzerVerifier<TestMethodNamingAnalyzer, TestMethodNamingCodeFixProvider>
            .VerifyDiagnosticAsync(TestClass("NUnit.Framework.TestCase<int>(1)", "Parses_Number"));

    // BS-FN-010: attributes derived from a test attribute ([SkippableFact] and the like) mark tests too.
    [Fact]
    public Task ReportsAttributeDerivedFromFact() =>
        AnalyzerVerifier<TestMethodNamingAnalyzer, TestMethodNamingCodeFixProvider>
            .VerifyDiagnosticAsync(FrameworkStubs + @"
public class SkippableFactAttribute : Xunit.FactAttribute { }

public class SampleTests
{
    [SkippableFact]
    public void [|Parses_Number|]() { }
}");

    // BS-FN-011: the message names the method without its verbatim @.
    [Fact]
    public async Task MessageNamesMethodWithoutVerbatimPrefix()
    {
        var diagnostics = await DiagnosticRunner.GetDiagnosticsAsync(
            new TestMethodNamingAnalyzer(),
            FrameworkStubs + @"
public class SampleTests
{
    [Xunit.Fact]
    public void @Verbatim_Name() { }
}",
            enable: "TFT001");

        var diagnostic = Assert.Single(diagnostics);
        // BS-UX-007: the rule checks underscores, not PascalCase (PARSES_EMPTY becomes PARSESEMPTY), so it says so.
        Assert.Equal(
            "Test method 'Verbatim_Name' should not contain underscores",
            diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture));
    }

    // Fix All checks each rename on its own. Adds_Item and Adds_item both become AddsItem, and renaming both
    // declared the method twice (CS0111). The first one in the file gets the name; the other keeps its diagnostic.
    [Fact]
    public Task FixAllRenamesOnlyTheFirstOfTwoMethodsThatGetTheSameName() =>
        FixAllVerifier<TestMethodNamingAnalyzer, TestMethodNamingCodeFixProvider>.VerifyFixAllAsync(
            FrameworkStubs + @"
public class SampleTests
{
    [Xunit.Fact]
    public void Adds_Item() { }

    [Xunit.Fact]
    public void Adds_item() { }

    [Xunit.Fact]
    public void Removes_Item() { }
}",
            "Rename to 'AddsItem'",
            FrameworkStubs + @"
public class SampleTests
{
    [Xunit.Fact]
    public void AddsItem() { }

    [Xunit.Fact]
    public void Adds_item() { }

    [Xunit.Fact]
    public void RemovesItem() { }
}");

    // A partial class spans files, and Fix All over the project sees both parts: the method in the first file gets
    // the name, wherever the batch fixer starts.
    [Fact]
    public Task FixAllInProjectRenamesOnlyTheFirstOfTwoMethodsInAPartialClass() =>
        FixAllVerifier<TestMethodNamingAnalyzer, TestMethodNamingCodeFixProvider>.VerifyFixAllInProjectAsync(
            new[]
            {
                FrameworkStubs + @"
public partial class SampleTests
{
    [Xunit.Fact]
    public void Adds_Item() { }
}",
                @"
public partial class SampleTests
{
    [Xunit.Fact]
    public void Adds_item() { }

    [Xunit.Fact]
    public void Removes_Item() { }
}",
            },
            "Rename to 'AddsItem'",
            new[]
            {
                FrameworkStubs + @"
public partial class SampleTests
{
    [Xunit.Fact]
    public void AddsItem() { }
}",
                @"
public partial class SampleTests
{
    [Xunit.Fact]
    public void Adds_item() { }

    [Xunit.Fact]
    public void RemovesItem() { }
}",
            });

    // The same names in two classes don't clash.
    [Fact]
    public Task FixAllRenamesTheSameNameInTwoClasses() =>
        FixAllVerifier<TestMethodNamingAnalyzer, TestMethodNamingCodeFixProvider>.VerifyFixAllAsync(
            FrameworkStubs + @"
public class FirstTests
{
    [Xunit.Fact]
    public void Adds_Item() { }
}

public class SecondTests
{
    [Xunit.Fact]
    public void Adds_Item() { }
}",
            "Rename to 'AddsItem'",
            FrameworkStubs + @"
public class FirstTests
{
    [Xunit.Fact]
    public void AddsItem() { }
}

public class SecondTests
{
    [Xunit.Fact]
    public void AddsItem() { }
}");

    // PR #21 review: the Fix All provider rebuilds the request, and a rebuilt request can't carry the span that
    // "Fix all in containing member/type" needs (FixAllContext doesn't expose it). Those scopes aren't offered.
    [Fact]
    public void FixAllOffersOnlyScopesThatDoNotNeedTheRequestSpan() =>
        Assert.Equal(
            new[] { Microsoft.CodeAnalysis.CodeFixes.FixAllScope.Document, Microsoft.CodeAnalysis.CodeFixes.FixAllScope.Project, Microsoft.CodeAnalysis.CodeFixes.FixAllScope.Solution },
            new TestMethodNamingCodeFixProvider().GetFixAllProvider()!.GetSupportedFixAllScopes());

    // PR #21 round 3: a method whose own rename can't work (AddsItem() already exists) doesn't claim the name, so
    // a later method that can take it as an overload still gets it.
    [Fact]
    public Task FixAllLetsALaterMethodHaveANameTheFirstCannotTake() =>
        FixAllVerifier<TestMethodNamingAnalyzer, TestMethodNamingCodeFixProvider>.VerifyFixAllAsync(
            FrameworkStubs + @"
public class SampleTests
{
    public void AddsItem() { }

    [Xunit.Fact]
    public void Adds_Item() { }

    [Xunit.Theory]
    public void Adds_item(int x) { }
}",
            "Rename to 'AddsItem'",
            FrameworkStubs + @"
public class SampleTests
{
    public void AddsItem() { }

    [Xunit.Fact]
    public void Adds_Item() { }

    [Xunit.Theory]
    public void AddsItem(int x) { }
}");

    // PR #21 round 3: dotnet format asks without a key when the first diagnostic it finds has no fix. The batch
    // fixer then matched nothing; the provider's own key is filled in instead.
    [Fact]
    public async Task FixAllWithoutAKeyFixesWhatHasAFix()
    {
        var changed = await FixAllVerifier<TestMethodNamingAnalyzer, TestMethodNamingCodeFixProvider>.FixAllWithoutKeyAsync(FrameworkStubs + @"
public class SampleTests
{
    [Xunit.Fact]
    public void _1() { }

    [Xunit.Fact]
    public void Removes_Item() { }
}").ConfigureAwait(true);

        Assert.NotNull(changed);
        Assert.Contains("public void RemovesItem()", changed, StringComparison.Ordinal);
        Assert.Contains("public void _1()", changed, StringComparison.Ordinal);
    }
}
