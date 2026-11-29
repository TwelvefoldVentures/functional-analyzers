using System.Diagnostics.CodeAnalysis;
using Twelvefold.FunctionalAnalyzers.Analyzers;
using Twelvefold.FunctionalAnalyzers.CodeFixes;
using Twelvefold.FunctionalAnalyzers.Tests.Verifiers;
using Xunit;

namespace Twelvefold.FunctionalAnalyzers.Tests.Analyzers;

[SuppressMessage("Usage", "CA1515:Consider making public types internal", Justification = "xUnit requires public test classes for discovery.")]
[Trait("Category", "Unit")]
public partial class ThrowInFunctionalReturnAnalyzerTests
{
    private const string Usings = @"using System;
using System.Threading.Tasks;
using LanguageExt;
using LanguageExt.Common;
using static LanguageExt.Prelude;
";

    private static Task VerifyDiagnosticAsync(string source) =>
        AnalyzerVerifier<ThrowInFunctionalReturnAnalyzer, ThrowInFunctionalReturnCodeFixProvider>.VerifyDiagnosticAsync(source);

    private static Task VerifyNoDiagnosticAsync(string source) =>
        AnalyzerVerifier<ThrowInFunctionalReturnAnalyzer, ThrowInFunctionalReturnCodeFixProvider>.VerifyNoDiagnosticAsync(source);

    private static Task VerifyCodeFixAsync(string source, string fixedSource) =>
        AnalyzerVerifier<ThrowInFunctionalReturnAnalyzer, ThrowInFunctionalReturnCodeFixProvider>.VerifyCodeFixAsync(source, fixedSource);

    // "Return None" comes from its own provider, which has no Fix All (see ReturnNoneComesFromAProviderWithoutFixAll).
    private static Task VerifyNoneFixAsync(string source, string fixedSource) =>
        AnalyzerVerifier<ThrowInFunctionalReturnAnalyzer, ThrowInOptionReturnCodeFixProvider>.VerifyCodeFixAsync(source, fixedSource);

    // Neither provider may offer a fix.
    private static async Task VerifyNoFixAsync(string source)
    {
        await AnalyzerVerifier<ThrowInFunctionalReturnAnalyzer, ThrowInFunctionalReturnCodeFixProvider>.VerifyNoFixAsync(source).ConfigureAwait(true);
        await AnalyzerVerifier<ThrowInFunctionalReturnAnalyzer, ThrowInOptionReturnCodeFixProvider>.VerifyNoFixAsync(source).ConfigureAwait(true);
    }

    private static string MethodReturning(string returnType) => Usings + $@"
public class Sample
{{
    public {returnType} Run()
    {{
        [|throw new InvalidOperationException();|]
    }}
}}";

    // Types present in both LanguageExt v4 and v5.
    [Theory]
    [InlineData("Either<Error, int>")]
    [InlineData("Option<int>")]
    [InlineData("Fin<int>")]
    [InlineData("Validation<Error, int>")]
    [InlineData("Try<int>")]
    [InlineData("Eff<int>")]
    [InlineData("Task<Either<Error, int>>")]
    [InlineData("ValueTask<Option<int>>")]
    public Task ReportsThrowInMemberReturningFunctionalType(string returnType) =>
        VerifyDiagnosticAsync(MethodReturning(returnType));

#if LANGUAGEEXT_V4
    [Theory]
    [InlineData("Aff<int>")]
    [InlineData("TryAsync<int>")]
    [InlineData("TryOption<int>")]
    [InlineData("TryOptionAsync<int>")]
    [InlineData("EitherAsync<Error, int>")]
    [InlineData("OptionAsync<int>")]
    public Task ReportsThrowInMemberReturningV4OnlyType(string returnType) =>
        VerifyDiagnosticAsync(MethodReturning(returnType));
#endif

#if LANGUAGEEXT_V5
    [Theory]
    [InlineData("IO<int>")]
    [InlineData("OptionT<IO, int>")]
    [InlineData("FinT<IO, int>")]
    [InlineData("TryT<IO, int>")]
    [InlineData("EitherT<Error, IO, int>")]
    public Task ReportsThrowInMemberReturningV5OnlyType(string returnType) =>
        VerifyDiagnosticAsync(MethodReturning(returnType));
#endif

    [Fact]
    public Task DoesNotReportThrowInMemberReturningPlainType() =>
        VerifyNoDiagnosticAsync(Usings + @"
public class Sample
{
    public int Run()
    {
        throw new InvalidOperationException();
    }
}");

    [Fact]
    public Task DoesNotReportThrowInsideLambdaReturningPlainType() =>
        VerifyNoDiagnosticAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Run()
    {
        Func<int> parse = () => throw new FormatException();
        return Right<Error, int>(1);
    }
}");

    [Fact]
    public Task ReportsThrowInLambdaReturningEither() =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public Func<int, Either<Error, int>> Run() =>
        value => value > 0 ? value : [|throw new ArgumentOutOfRangeException(nameof(value))|];
}");

    [Fact]
    public Task ReportsThrowInLocalFunctionReturningOption() =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public int Run()
    {
        return Find().IfNone(0);

        Option<int> Find()
        {
            [|throw new InvalidOperationException();|]
        }
    }
}");

    // BS-FN-009: Nullable<T> around a LanguageExt struct (Either is a struct in v4, a class in v5).
    [Theory]
    [InlineData("Option<int>?")]
    [InlineData("Either<Error, int>?")]
    [InlineData("Task<Option<int>?>")]
    // BS2-FN-006: the task itself can be nullable too, whether it is a class (Task) or a struct (ValueTask).
    [InlineData("Task<Option<int>>?")]
    [InlineData("ValueTask<Option<int>>?")]
    [InlineData("ValueTask<Option<int>?>?")]
    public Task ReportsThrowInMemberReturningNullableFunctionalType(string returnType) =>
        VerifyDiagnosticAsync(Usings + @"
#nullable enable
public class Sample
{
    public " + returnType + @" Run()
    {
        [|throw new InvalidOperationException();|]
    }
}");

    // BS-UX-006: the message names the kind of function that decides, not always "member".
    [Theory]
    [InlineData("public Either<Error, int> Run() => throw new InvalidOperationException();", "a method")]
    [InlineData("public Func<Either<Error, int>> Run() => () => throw new InvalidOperationException();", "a lambda")]
    [InlineData("public int Run() { Either<Error, int> Local() => throw new InvalidOperationException(); return 0; }", "a local function")]
    [InlineData("public Either<Error, int> Value => throw new InvalidOperationException();", "a property")]
    [InlineData("public Either<Error, int> Value { get { throw new InvalidOperationException(); } }", "a property")]
    [InlineData("public static implicit operator Either<Error, int>(Sample s) => throw new InvalidOperationException();", "an operator")]
    // BS2-UX-005: an indexer isn't a property to its reader, and "delegate { }" isn't a lambda.
    [InlineData("public Either<Error, int> this[int index] => throw new InvalidOperationException();", "an indexer")]
    [InlineData("public Either<Error, int> this[int index] { get { throw new InvalidOperationException(); } }", "an indexer")]
    [InlineData("public Func<Either<Error, int>> Run() => delegate { throw new InvalidOperationException(); };", "an anonymous method")]
    public async Task MessageNamesTheKindOfFunction(string member, string kind)
    {
        var diagnostics = await DiagnosticRunner.GetDiagnosticsWithLanguageExtAsync(
            new ThrowInFunctionalReturnAnalyzer(),
            Usings + "public class Sample { " + member + " }");

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(
            $"Do not throw inside {kind} that returns a LanguageExt type; return a failure instead",
            diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture));
    }

#if LANGUAGEEXT_V4
    // PR #11 review: on v4 Either is a struct, so Task<Either<Error, int>?> takes the Nullable<T> path too.
    [Fact]
    public Task CodeFixWrapsLeftForTaskOfNullableEitherOnV4() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public Task<Either<Error, int>?> Run()
    {
        [|throw new InvalidOperationException();|]
    }
}",
            Usings + @"
public class Sample
{
    public Task<Either<Error, int>?> Run()
    {
        return Task.FromResult<Either<Error, int>?>(Left<Error, int>(Error.New(new InvalidOperationException())));
    }
}");
#endif

    // PR #11 review: the TFP001 doc's test-project examples. The throw is flagged when Match produces a LanguageExt
    // value (Right returns the Option), and not when Match produces a plain value.
    [Fact]
    public Task DocExampleReportsThrowWhenMatchReturnsAnOption() =>
        VerifyDiagnosticAsync(Usings + @"
public class User { }

public class Tests
{
    public void FindsUser(Either<Error, Option<User>> result)
    {
        var user = result.Match(
            Left: _ => [|throw new InvalidOperationException(""Expected success"")|],
            Right: option => option);
    }
}");

    [Fact]
    public Task DocExampleDoesNotReportThrowWhenMatchReturnsAPlainValue() =>
        VerifyNoDiagnosticAsync(Usings + @"
public class User { }

public class Tests
{
    public void FindsUser(Either<Error, User> result)
    {
        var user = result.Match(
            Left: _ => throw new InvalidOperationException(""Expected success""),
            Right: u => u);
    }
}");

    private const string Tagging = @"
public static class Tagging
{
    public static T Tag<T>(this T exception, string tag) where T : Exception => exception;
}
";

    // ---- Break-squad run 3, PR H: fix quality ----

    private static string Crlf(string source) => source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);

    // ---- Break-squad run 3, PR I: rule accuracy ----

    // BS3-FN-008: an operator or conversion implemented explicitly for an interface is still an operator.
    [Fact]
    public async Task MessageCallsAnExplicitlyImplementedOperatorAnOperator()
    {
        var diagnostics = await DiagnosticRunner.GetDiagnosticsWithLanguageExtAsync(
            new ThrowInFunctionalReturnAnalyzer(),
            Usings + @"
public interface IOps<TSelf> where TSelf : IOps<TSelf>
{
    static abstract Option<int> operator +(TSelf a, TSelf b);
    static abstract implicit operator Option<int>(TSelf a);
}

public class Sample : IOps<Sample>
{
    static Option<int> IOps<Sample>.operator +(Sample a, Sample b) => throw new InvalidOperationException();
    static implicit IOps<Sample>.operator Option<int>(Sample a) => throw new InvalidOperationException();
}");

        Assert.Equal(2, diagnostics.Length);
        Assert.All(diagnostics, diagnostic => Assert.Equal(
            "Do not throw inside an operator that returns a LanguageExt type; return a failure instead",
            diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture)));
    }

    // A field or property initializer is not inside a method, accessor, local function or lambda, so a throw in
    // one isn't reported. The accessors of the same property are.
    [Fact]
    public Task DoesNotReportThrowInAFieldOrPropertyInitializer() =>
        VerifyNoDiagnosticAsync(Usings + @"
public class Sample
{
    private static bool Ready => true;

    public Option<string> Field = Ready ? Prelude.Some(""a"") : throw new InvalidOperationException();

    public Option<string> Property { get; } = Ready ? Prelude.Some(""a"") : throw new InvalidOperationException();

    public static Option<string> Shared { get; } = Ready ? Prelude.Some(""a"") : throw new InvalidOperationException();
}");
}
