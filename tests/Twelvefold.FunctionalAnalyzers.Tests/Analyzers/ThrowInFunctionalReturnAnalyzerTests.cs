using System.Diagnostics.CodeAnalysis;
using Twelvefold.FunctionalAnalyzers.Analyzers;
using Twelvefold.FunctionalAnalyzers.CodeFixes;
using Twelvefold.FunctionalAnalyzers.Tests.Verifiers;
using Xunit;

namespace Twelvefold.FunctionalAnalyzers.Tests.Analyzers;

[SuppressMessage("Usage", "CA1515:Consider making public types internal", Justification = "xUnit requires public test classes for discovery.")]
[Trait("Category", "Unit")]
public class ThrowInFunctionalReturnAnalyzerTests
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

    private static Task VerifyNoFixAsync(string source) =>
        AnalyzerVerifier<ThrowInFunctionalReturnAnalyzer, ThrowInFunctionalReturnCodeFixProvider>.VerifyNoFixAsync(source);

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

    [Fact]
    public Task CodeFixConvertsThrowIntoErrorLeft() =>
        VerifyCodeFixAsync(
            MethodReturning("Either<Error, int>"),
            Usings + @"
public class Sample
{
    public Either<Error, int> Run()
    {
        return Left<Error, int>(Error.New(new InvalidOperationException()));
    }
}");

    [Fact]
    public Task CodeFixConvertsThrowIntoExceptionLeft() =>
        VerifyCodeFixAsync(
            MethodReturning("Either<Exception, int>"),
            Usings + @"
public class Sample
{
    public Either<Exception, int> Run()
    {
        return Left<Exception, int>(new InvalidOperationException());
    }
}");

    [Fact]
    public Task CodeFixConvertsThrowIntoFinFailure() =>
        VerifyCodeFixAsync(
            MethodReturning("Fin<int>"),
            Usings + @"
public class Sample
{
    public Fin<int> Run()
    {
        return Error.New(new InvalidOperationException());
    }
}");

    [Fact]
    public Task CodeFixConvertsThrowIntoNone() =>
        VerifyCodeFixAsync(
            MethodReturning("Option<int>"),
            Usings + @"
public class Sample
{
    public Option<int> Run()
    {
        return Option<int>.None;
    }
}");

    [Fact]
    public Task CodeFixConvertsThrowExpressionBody() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public Either<Error, int> Run() => [|throw new InvalidOperationException()|];
}",
            Usings + @"
public class Sample
{
    public Either<Error, int> Run() => Left<Error, int>(Error.New(new InvalidOperationException()));
}");

    [Fact]
    public Task CodeFixWrapsTaskOfEitherWithFromResult() =>
        VerifyCodeFixAsync(
            MethodReturning("Task<Either<Error, int>>"),
            Usings + @"
public class Sample
{
    public Task<Either<Error, int>> Run()
    {
        return Task.FromResult<Either<Error, int>>(Left<Error, int>(Error.New(new InvalidOperationException())));
    }
}");

    [Fact]
    public Task CodeFixInAsyncMethodReturnsInnerValue() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public async Task<Option<int>> RunAsync()
    {
        await Task.Yield();
        [|throw new InvalidOperationException();|]
    }
}",
            Usings + @"
public class Sample
{
    public async Task<Option<int>> RunAsync()
    {
        await Task.Yield();
        return Option<int>.None;
    }
}");

    [Fact]
    public Task NoCodeFixForCustomErrorType() =>
        VerifyNoFixAsync(Usings + @"
public sealed record MyError(string Message);

public class Sample
{
    public Either<MyError, int> Run()
    {
        [|throw new InvalidOperationException();|]
    }
}");

    [Fact]
    public Task NoCodeFixForRethrow() =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Run()
    {
        try
        {
            return 1;
        }
        catch (InvalidOperationException)
        {
            [|throw;|]
        }
    }
}");
}
