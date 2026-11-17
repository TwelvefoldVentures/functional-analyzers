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

    // A throw expression outside return position can't become a failure value: the surrounding
    // expression expects the plain type (CS0019 for ??).
    [Fact]
    public Task NoCodeFixForThrowExpressionInCoalesceAssignment() =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Run(string s)
    {
        var text = s ?? [|throw new ArgumentNullException(nameof(s))|];
        return Right<Error, int>(text.Length);
    }
}");

    [Fact]
    public Task NoCodeFixForThrowExpressionInArgument() =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Run(bool ok)
    {
        return Right<Error, int>(ok ? 1 : [|throw new InvalidOperationException()|]);
    }
}");

    [Fact]
    public Task CodeFixConvertsThrowInConditionalReturn() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public Either<Error, int> Run(bool ok)
    {
        return ok ? Right<Error, int>(1) : [|throw new InvalidOperationException()|];
    }
}",
            Usings + @"
public class Sample
{
    public Either<Error, int> Run(bool ok)
    {
        return ok ? Right<Error, int>(1) : Left<Error, int>(Error.New(new InvalidOperationException()));
    }
}");

    // ValueTask.FromResult only exists on .NET 5+; the constructor works on every target.
    [Fact]
    public Task CodeFixWrapsValueTaskWithConstructor() =>
        VerifyCodeFixAsync(
            MethodReturning("ValueTask<Fin<int>>"),
            Usings + @"
public class Sample
{
    public ValueTask<Fin<int>> Run()
    {
        return new ValueTask<Fin<int>>(Error.New(new InvalidOperationException()));
    }
}");

    // int and Error have no common type, so a bare Error.New in a ?: branch needs C# 9 target typing.
    // The cast makes the branch a Fin on every language version and both LanguageExt versions.
    [Fact]
    public Task CodeFixCastsFinFailureInConditionalBranch() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public Fin<int> Run(bool ok)
    {
        return ok ? 1 : [|throw new InvalidOperationException()|];
    }
}",
            Usings + @"
public class Sample
{
    public Fin<int> Run(bool ok)
    {
        return ok ? 1 : (Fin<int>)Error.New(new InvalidOperationException());
    }
}");

    [Fact]
    public Task CodeFixConvertsThrowInSwitchExpressionArm() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public Either<Error, int> Run(int n) => n switch
    {
        1 => Right<Error, int>(1),
        _ => [|throw new InvalidOperationException()|],
    };
}",
            Usings + @"
public class Sample
{
    public Either<Error, int> Run(int n) => n switch
    {
        1 => Right<Error, int>(1),
        _ => Left<Error, int>(Error.New(new InvalidOperationException())),
    };
}");

    // A throw that is a lambda's whole body is the lambda's returned value.
    [Fact]
    public Task CodeFixReplacesThrowAsFinLambdaBody() =>
        VerifyCodeFixAsync(Usings + @"
public class Sample
{
    public Func<Fin<int>> Make() => () => [|throw new InvalidOperationException()|];
}", Usings + @"
public class Sample
{
    public Func<Fin<int>> Make() => () => Error.New(new InvalidOperationException());
}");

    [Fact]
    public Task CodeFixReplacesThrowAsEitherLambdaBody() =>
        VerifyCodeFixAsync(Usings + @"
public class Sample
{
    public Func<Either<Error, int>> Make() => () => [|throw new InvalidOperationException()|];
}", Usings + @"
public class Sample
{
    public Func<Either<Error, int>> Make() => () => Left<Error, int>(Error.New(new InvalidOperationException()));
}");

    // BS-FX-016: a return skips the member's own catch, which the throw would have run.
    [Fact]
    public Task NoFixForThrowInsideTryWithCatch() =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Parse(string s)
    {
        try
        {
            if (s.Length == 0)
            {
                [|throw new FormatException(""empty"");|]
            }

            return int.Parse(s);
        }
        catch (FormatException)
        {
            return 0;
        }
    }
}");

    [Fact]
    public Task NoFixForThrowInsideTryWithCatchInOuterBlock() =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Parse(string s)
    {
        try
        {
            try
            {
                [|throw new FormatException(""empty"");|]
            }
            finally
            {
                System.Console.WriteLine();
            }
        }
        catch
        {
            return 0;
        }
    }
}");

    [Fact]
    public Task CodeFixForThrowInsideTryWithOnlyFinally() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public Either<Error, int> Parse(string s)
    {
        try
        {
            [|throw new FormatException(""empty"");|]
        }
        finally
        {
            System.Console.WriteLine();
        }
    }
}",
            Usings + @"
public class Sample
{
    public Either<Error, int> Parse(string s)
    {
        try
        {
            return Left<Error, int>(Error.New(new FormatException(""empty"")));
        }
        finally
        {
            System.Console.WriteLine();
        }
    }
}");

    // BS2-FX-009: a return can't leave a finally block (CS0157), so the fix isn't offered there.
    [Fact]
    public Task NoFixForThrowInsideFinallyBlock() =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Parse(string s)
    {
        try
        {
            return s.Length;
        }
        finally
        {
            if (s.Length == 0)
            {
                [|throw new FormatException(""empty"");|]
            }
        }
    }
}");

    [Fact]
    public Task CodeFixForThrowInsideCatchClause() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public Either<Error, int> Parse(string s)
    {
        try
        {
            return int.Parse(s);
        }
        catch (FormatException ex)
        {
            [|throw new InvalidOperationException(""bad"", ex);|]
        }
    }
}",
            Usings + @"
public class Sample
{
    public Either<Error, int> Parse(string s)
    {
        try
        {
            return int.Parse(s);
        }
        catch (FormatException ex)
        {
            return Left<Error, int>(Error.New(new InvalidOperationException(""bad"", ex)));
        }
    }
}");

    [Fact]
    public Task CodeFixForThrowInLambdaInsideTryWithCatch() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public Func<Either<Error, int>> Make()
    {
        try
        {
            return () => [|throw new InvalidOperationException()|];
        }
        catch (InvalidOperationException)
        {
            return () => 0;
        }
    }
}",
            Usings + @"
public class Sample
{
    public Func<Either<Error, int>> Make()
    {
        try
        {
            return () => Left<Error, int>(Error.New(new InvalidOperationException()));
        }
        catch (InvalidOperationException)
        {
            return () => 0;
        }
    }
}");

    // BS-UX-001: Fix All started from "Return Left" must not also drop an Option throw's exception.
    [Fact]
    public Task FixAllReturnLeftLeavesOptionThrowAlone() =>
        FixAllVerifier<ThrowInFunctionalReturnAnalyzer, ThrowInFunctionalReturnCodeFixProvider>.VerifyFixAllAsync(
            Usings + @"
public class Sample
{
    public Either<Error, int> Parse(string s) => s.Length > 0 ? s.Length : throw new FormatException(s);
    public Either<Error, int> Parse2(string s) => s.Length > 1 ? s.Length : throw new FormatException(s);
    public Option<int> Lookup(int id) => id >= 0 ? id : throw new InvalidOperationException(""index corrupt"");
}",
            "Return Left instead of throwing",
            Usings + @"
public class Sample
{
    public Either<Error, int> Parse(string s) => s.Length > 0 ? s.Length : Left<Error, int>(Error.New(new FormatException(s)));
    public Either<Error, int> Parse2(string s) => s.Length > 1 ? s.Length : Left<Error, int>(Error.New(new FormatException(s)));
    public Option<int> Lookup(int id) => id >= 0 ? id : throw new InvalidOperationException(""index corrupt"");
}");

    // D6 (BS2-CF-004): the None fix drops the exception, so it must be applied one at a time, with its title in
    // view. It has no Fix All key; Left and Fin keep theirs.
    [Fact]
    public async Task ReturnNoneHasNoFixAllKey()
    {
        var actions = await FixAllVerifier<ThrowInFunctionalReturnAnalyzer, ThrowInFunctionalReturnCodeFixProvider>.GetOfferedActionsAsync(
            Usings + @"
public class Sample
{
    public Either<Error, int> Parse(string s) => s.Length > 0 ? s.Length : throw new FormatException(s);
    public Fin<int> Count(string s) => s.Length > 0 ? s.Length : throw new FormatException(s);
    public Option<int> Lookup(int id) => id >= 0 ? id : throw new InvalidOperationException(""index corrupt"");
}").ConfigureAwait(true);

        Assert.Equal(
            new (string, string?)[]
            {
                ("Return Left instead of throwing", "ThrowInFunctionalReturnCodeFixProvider.Left"),
                ("Return a Fin failure instead of throwing", "ThrowInFunctionalReturnCodeFixProvider.Fin"),
                ("Return None instead of throwing (drops the exception)", null),
            },
            actions);
    }

    // D6: dotnet format starts Fix All from the first throw it finds. When that is an Option throw the key is
    // missing, and a missing key matches every other key-less action, so the batch fixer would still turn every
    // Option throw into None. The provider refuses a Fix All without a key instead.
    [Fact]
    public async Task FixAllWithoutAKeyAppliesNothing()
    {
        var changed = await FixAllVerifier<ThrowInFunctionalReturnAnalyzer, ThrowInFunctionalReturnCodeFixProvider>.FixAllWithoutKeyAsync(
            Usings + @"
public class Sample
{
    public Option<int> Lookup(int id) => id >= 0 ? id : throw new InvalidOperationException(""index corrupt"");
    public Option<int> Find(int id) => throw new InvalidOperationException(""db down"");
    public Either<Error, int> Parse(string s) => s.Length > 0 ? s.Length : throw new FormatException(s);
}").ConfigureAwait(true);

        Assert.Null(changed);
    }

    // BS2-FX-012: with another using static that also has Left, the bare name is ambiguous (CS0121).
    [Fact]
    public Task CodeFixQualifiesLeftWhenAnotherStaticImportHasLeftToo() =>
        VerifyCodeFixAsync(
            "using static Helpers;\n" + Usings + @"
public static class Helpers
{
    public static Either<L, R> Left<L, R>(L left) => default;
}

public class Sample
{
    public Either<Error, int> Run(int x) => x > 0 ? x : [|throw new ArgumentException(""neg"")|];
}",
            "using static Helpers;\n" + Usings + @"
public static class Helpers
{
    public static Either<L, R> Left<L, R>(L left) => default;
}

public class Sample
{
    public Either<Error, int> Run(int x) => x > 0 ? x : Prelude.Left<Error, int>(Error.New(new ArgumentException(""neg"")));
}");

    // BS-FX-009: a member named Error (or Prelude) hides the type in Error.New(…).
    [Fact]
    public Task CodeFixQualifiesErrorWhenMemberIsNamedError() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Result
{
    public string Error { get; set; } = """";

    public Either<Error, int> Run(int x)
    {
        if (x < 0)
        {
            [|throw new ArgumentOutOfRangeException(nameof(x));|]
        }

        return x;
    }
}",
            Usings + @"
public class Result
{
    public string Error { get; set; } = """";

    public Either<Error, int> Run(int x)
    {
        if (x < 0)
        {
            return Left<Error, int>(global::LanguageExt.Common.Error.New(new ArgumentOutOfRangeException(nameof(x))));
        }

        return x;
    }
}");

    [Fact]
    public Task CodeFixQualifiesPreludeWhenMemberIsNamedPrelude() =>
        VerifyCodeFixAsync(
            @"using System;
using LanguageExt;
using LanguageExt.Common;

public class Result
{
    public static int Prelude => 0;

    public Either<Error, int> Run(int x)
    {
        if (x < 0)
        {
            [|throw new ArgumentOutOfRangeException(nameof(x));|]
        }

        return x;
    }
}",
            @"using System;
using LanguageExt;
using LanguageExt.Common;

public class Result
{
    public static int Prelude => 0;

    public Either<Error, int> Run(int x)
    {
        if (x < 0)
        {
            return global::LanguageExt.Prelude.Left<Error, int>(Error.New(new ArgumentOutOfRangeException(nameof(x))));
        }

        return x;
    }
}");

    // BS-FX-010: comments inside the throw survive.
    [Fact]
    public Task CodeFixKeepsCommentsInsideThrowStatement() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public Either<Error, int> Run(int x)
    {
        if (x < 0)
        {
            [|throw /* rule 7 */ new ArgumentOutOfRangeException(nameof(x)) /* see spec */;|] // trailing
        }

        return x;
    }
}",
            Usings + @"
public class Sample
{
    public Either<Error, int> Run(int x)
    {
        if (x < 0)
        {
            return /* rule 7 */ Left<Error, int>(Error.New(new ArgumentOutOfRangeException(nameof(x)))) /* see spec */; // trailing
        }

        return x;
    }
}");

    [Fact]
    public Task CodeFixKeepsCommentAfterThrowKeywordInExpression() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public Either<Error, int> Run(int x) => x > 0 ? x : [|throw /* why */ new ArgumentException(""neg"")|];
}",
            Usings + @"
public class Sample
{
    public Either<Error, int> Run(int x) => x > 0 ? x : /* why */ Left<Error, int>(Error.New(new ArgumentException(""neg"")));
}");

    // BS2-RS-003: an inactive #if block between throw and the exception is code in another configuration.
    [Fact]
    public Task NoCodeFixWhenAnInactiveDirectiveBlockSitsInsideThrowStatement() =>
        VerifyNoFixAsync(Usings + @"
public static class Errors
{
    public static Exception Last;
}

public class Sample
{
    public Either<Error, int> Run(int x)
    {
        if (x > 0)
        {
            return x;
        }

        [|throw
#if TRACE_ERRORS
            Errors.Last =
#endif
            new ArgumentException(""x"");|]
    }
}");

    // BS2-FX-006: with a comment beside it the #if/#else was kept, but only the active branch was converted,
    // so the other configuration stopped compiling (CS0029). Either configuration can be the active one.
    [Theory]
    [InlineData("", "new ArgumentException(\"debug\");", "new InvalidOperationException(\"release\")|];")]
    [InlineData("#define DEBUG\n", "new ArgumentException(\"debug\")|];", "new InvalidOperationException(\"release\");")]
    public Task NoCodeFixWhenThrowExpressionSpansConditionalBranches(string define, string whenDebug, string otherwise) =>
        VerifyNoFixAsync(define + Usings + @"
public class Sample
{
    public Either<Error, int> Run(int x) =>
        x > 0
            ? x
            : [|throw // reason
#if DEBUG
                " + whenDebug + @"
#else
                " + otherwise + @"
#endif
}");

    [Theory]
    [InlineData("", "new ArgumentException(\"debug\");", "new InvalidOperationException(\"release\");|]")]
    [InlineData("#define DEBUG\n", "new ArgumentException(\"debug\");|]", "new InvalidOperationException(\"release\");")]
    public Task NoCodeFixWhenThrowStatementSpansConditionalBranches(string define, string whenDebug, string otherwise) =>
        VerifyNoFixAsync(define + Usings + @"
public class Sample
{
    public Either<Error, int> Run(int x)
    {
        if (x < 0)
            [|throw // reason
#if DEBUG
                " + whenDebug + @"
#else
                " + otherwise + @"
#endif
        return x;
    }
}");

    // The same rule for a directive anywhere in the throw: the fix doesn't rewrite code that holds one.
    [Fact]
    public Task NoCodeFixWhenADirectiveSitsInsideTheException() =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Run(int x)
    {
        if (x < 0)
        {
            [|throw new ArgumentException(
#if DEBUG
                ""debug""
#else
                ""release""
#endif
                );|]
        }

        return x;
    }
}");

    // A directive before the throw isn't part of it, and the fix leaves it where it is.
    [Fact]
    public Task CodeFixKeepsDirectivesBeforeTheThrow() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public static int Count;

    public Either<Error, int> Run(int x)
    {
        if (x < 0)
        {
#pragma warning disable CS0168
            [|throw new ArgumentOutOfRangeException(nameof(x));|]
#pragma warning restore CS0168
        }

        return x;
    }
}",
            Usings + @"
public class Sample
{
    public static int Count;

    public Either<Error, int> Run(int x)
    {
        if (x < 0)
        {
#pragma warning disable CS0168
            return Left<Error, int>(Error.New(new ArgumentOutOfRangeException(nameof(x))));
#pragma warning restore CS0168
        }

        return x;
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

    // PR #9 review: a comment on its own line between throw and the exception survives.
    [Fact]
    public Task CodeFixKeepsOwnLineCommentBeforeException() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public Either<Error, int> Run(int x)
    {
        if (x < 0)
        {
            [|throw
                // rule 7
                new ArgumentOutOfRangeException(nameof(x));|]
        }

        return x;
    }
}",
            Usings + @"
public class Sample
{
    public Either<Error, int> Run(int x)
    {
        if (x < 0)
        {
            return
                // rule 7
                Left<Error, int>(Error.New(new ArgumentOutOfRangeException(nameof(x))));
        }

        return x;
    }
}");

    // PR #10 review: the FromResult type argument keeps the nullable, or Task<Option<int>> wouldn't convert to
    // Task<Option<int>?> and the fix would silently not be offered.
    [Fact]
    public Task CodeFixWrapsFailureForTaskOfNullableFunctionalType() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public Task<Option<int>?> Run()
    {
        [|throw new InvalidOperationException();|]
    }
}",
            Usings + @"
public class Sample
{
    public Task<Option<int>?> Run()
    {
        return Task.FromResult<Option<int>?>(Option<int>.None);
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

    // BS2-FN-006: the fix builds the ValueTask, which converts to the nullable one.
    [Fact]
    public Task CodeFixWrapsFailureForNullableValueTask() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public ValueTask<Option<int>>? Run()
    {
        [|throw new InvalidOperationException();|]
    }
}",
            Usings + @"
public class Sample
{
    public ValueTask<Option<int>>? Run()
    {
        return new ValueTask<Option<int>>(Option<int>.None);
    }
}");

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

    // ---- Break-squad run 3, PR G ----

    // BS3-RS-001 (owner call D10): the catch test reads the code of the configuration the fix runs in. A catch
    // inside an inactive #if branch isn't code there, so a member with a conditional directive can't be judged.
    [Fact]
    public Task NoCodeFixWhenACatchSitsInAnInactiveBranch() =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    public static int Compensations;

    public Either<Error, int> Reserve(int quantity)
    {
        try
        {
            if (quantity > 10)
            {
                [|throw new InvalidOperationException(""over the limit"");|]
            }

            return quantity;
        }
#if COMPENSATE
        catch (InvalidOperationException)
        {
            Compensations++;
            return 10;
        }
#endif
        finally
        {
            Compensations += 0;
        }
    }
}");

    // The accepted cost: a conditional directive anywhere in the member turns the fix off, also one that has
    // nothing to do with the throw, and one in a local function.
    [Theory]
    [InlineData("#if AUDIT\n        Count++;\n#endif")]
    [InlineData("#if DEBUG\n        Count++;\n#else\n        Count--;\n#endif")]
    [InlineData("void Audit()\n        {\n#if AUDIT\n            Count++;\n#endif\n        }\n\n        Audit();")]
    public Task NoCodeFixInMemberWithAConditionalDirective(string code) =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    public static int Count;

    public Either<Error, int> Run(int x)
    {
        " + code + @"
        if (x < 0)
        {
            [|throw new ArgumentOutOfRangeException(nameof(x));|]
        }

        return x;
    }
}");

    // Other members aren't read, so their directives don't count, and neither does one in front of this member.
    [Fact]
    public Task CodeFixNextToMembersWithConditionalDirectives() =>
        VerifyCodeFixAsync(
            Usings + @"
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

    public Either<Error, int> Run(int x)
    {
        [|throw new ArgumentOutOfRangeException(nameof(x));|]
    }

#if AUDIT
    public void More() { }
#endif
}",
            Usings + @"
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

    public Either<Error, int> Run(int x)
    {
        return Left<Error, int>(Error.New(new ArgumentOutOfRangeException(nameof(x))));
    }

#if AUDIT
    public void More() { }
#endif
}");

    private const string Tagging = @"
public static class Tagging
{
    public static T Tag<T>(this T exception, string tag) where T : Exception => exception;
}
";

    // BS3-RS-003 (owner call D10): a directive directly behind a throw expression. An inactive block there
    // continues the exception; after the fix it would apply to the returned failure instead.
    [Theory]
    [InlineData("", "[|throw new FormatException(s)|]\n#if TRACE_ERRORS\n                .Tag(\"parse\")\n#endif")]
    [InlineData("#define TRACE_ERRORS\n", "[|throw new FormatException(s)\n#if TRACE_ERRORS\n                .Tag(\"parse\")|]\n#endif")]
    public Task NoCodeFixWhenAConditionalBlockFollowsTheThrowExpression(string define, string thrown) =>
        VerifyNoFixAsync(define + Usings + Tagging + @"
public class Sample
{
    public Either<Error, int> Parse(string s) =>
        int.TryParse(s, out var n)
            ? n
            : " + thrown + @"
            ;
}");

    // Any directive there, not only a conditional one: the same rule as for a directive inside the throw.
    [Fact]
    public Task NoCodeFixWhenADirectiveFollowsTheThrowExpression() =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Parse(string s) =>
        int.TryParse(s, out var n)
            ? n
            : [|throw new FormatException(s)|]
#pragma warning disable CS0168
            ;
#pragma warning restore CS0168
}");

    // #17 review round 2: in top-level statements the whole file counts. A block that is switched off behind
    // the statements hangs on the type that follows them.
    [Fact]
    public Task NoCodeFixInTopLevelStatementsOfAFileWithAConditionalDirective() =>
        AnalyzerVerifier<ThrowInFunctionalReturnAnalyzer, ThrowInFunctionalReturnCodeFixProvider>.VerifyNoFixAsync(
            Usings + @"
Console.WriteLine(Run(1));

Either<Error, int> Run(int x)
{
    [|throw new ArgumentOutOfRangeException(nameof(x));|]
}
#if AUDIT
Console.WriteLine(2);
#endif

public static class Extra { }
",
            null,
            "CS8805");

    // ---- Break-squad run 3, PR H: fix quality ----

    private static string Crlf(string source) => source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);

    // BS3-RS-004: applied the way a host applies it (with its clean-up pass), the fix changes the throw and
    // nothing else. A return statement made with a default semicolon let the host write its own line ending
    // and re-indent the statement that follows.
    [Fact]
    public Task AppliedFixLeavesNeighbouringLinesAlone() =>
        FixAllVerifier<ThrowInFunctionalReturnAnalyzer, ThrowInFunctionalReturnCodeFixProvider>.VerifyAppliedFixAsync(
            Crlf(Usings + @"
public class Sample
{
  public Either<Error, int> Run(int i)
  {
    if (i > 0)
      throw new Exception(""a"");
    return i;
  }
}"),
            Crlf(Usings + @"
public class Sample
{
  public Either<Error, int> Run(int i)
  {
    if (i > 0)
      return Left<Error, int>(Error.New(new Exception(""a"")));
    return i;
  }
}"));

    // BS3-RS-006: a comment on its own line in front of the semicolon belongs to the semicolon and stays.
    [Fact]
    public Task CodeFixKeepsCommentBeforeTheSemicolon() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public Either<Error, int> Run(int x)
    {
        [|throw new ArgumentOutOfRangeException(nameof(x))
            // not retried: see the runbook
            ;|]
    }
}",
            Usings + @"
public class Sample
{
    public Either<Error, int> Run(int x)
    {
        return Left<Error, int>(Error.New(new ArgumentOutOfRangeException(nameof(x))))
            // not retried: see the runbook
            ;
    }
}");

    // BS3-RS-006: /** */ is a comment too (documentation-comment trivia when the parser reads doc comments).
    [Fact]
    public Task CodeFixKeepsDocStyleCommentBetweenThrowAndException() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public Either<Error, int> Run(int x)
    {
        [|throw /** documented failure F-17 */ new InvalidOperationException(""f"");|]
    }
}",
            Usings + @"
public class Sample
{
    public Either<Error, int> Run(int x)
    {
        return /** documented failure F-17 */ Left<Error, int>(Error.New(new InvalidOperationException(""f"")));
    }
}");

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
}
