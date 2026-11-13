using System.Diagnostics.CodeAnalysis;
using Twelvefold.FunctionalAnalyzers.Analyzers;
using Twelvefold.FunctionalAnalyzers.CodeFixes;
using Twelvefold.FunctionalAnalyzers.Tests.Verifiers;
using Xunit;

namespace Twelvefold.FunctionalAnalyzers.Tests.Analyzers;

[SuppressMessage("Usage", "CA1515:Consider making public types internal", Justification = "xUnit requires public test classes for discovery.")]
[Trait("Category", "Unit")]
public class MatchWithoutLoggingAnalyzerTests
{
    private const string Usings = @"using LanguageExt;
using LanguageExt.Common;
using Microsoft.Extensions.Logging;
";

    private static Task VerifyDiagnosticAsync(string source) =>
        AnalyzerVerifier<MatchWithoutLoggingAnalyzer, MatchWithoutLoggingCodeFixProvider>.VerifyDiagnosticAsync(source);

    private static Task VerifyNoDiagnosticAsync(string source) =>
        AnalyzerVerifier<MatchWithoutLoggingAnalyzer, MatchWithoutLoggingCodeFixProvider>.VerifyNoDiagnosticAsync(source);

    private static Task VerifyCodeFixAsync(string source, string fixedSource) =>
        AnalyzerVerifier<MatchWithoutLoggingAnalyzer, MatchWithoutLoggingCodeFixProvider>.VerifyCodeFixAsync(source, fixedSource);

    private static Task VerifyNoFixAsync(string source) =>
        AnalyzerVerifier<MatchWithoutLoggingAnalyzer, MatchWithoutLoggingCodeFixProvider>.VerifyNoFixAsync(source);

    [Fact]
    public Task ReportsWhenLeftBranchLacksLogging() =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    private readonly ILogger<Sample> _logger;

    public Sample(ILogger<Sample> logger) => _logger = logger;

    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left => [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value));
}");

    [Fact]
    public Task DoesNotReportWhenLoggingPresent() =>
        VerifyNoDiagnosticAsync(Usings + @"
public class Sample
{
    private readonly ILogger<Sample> _logger;

    public Sample(ILogger<Sample> logger) => _logger = logger;

    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left =>
            {
                _logger.LogWarning(""Failure"");
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    [Fact]
    public Task DoesNotReportWhenAcknowledgedByComment() =>
        VerifyNoDiagnosticAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left =>
            {
                // TFP002: the caller logs this failure.
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    [Fact]
    public Task CodeFixAddsLoggingToExpressionLambdaUsingField() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    private readonly ILogger<Sample> _logger;

    public Sample(ILogger<Sample> logger) => _logger = logger;

    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left => [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + @"
public class Sample
{
    private readonly ILogger<Sample> _logger;

    public Sample(ILogger<Sample> logger) => _logger = logger;

    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left =>
            {
                _logger.LogWarning(""Returning Left: {Left}"", left);
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    [Fact]
    public Task CodeFixAddsLoggingInsideBlockLambdaUsingParameter() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILogger logger)
        => result.Match(
            Left: left =>
            {
                return [|Prelude.Left<Error, int>(left)|];
            },
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILogger logger)
        => result.Match(
            Left: left =>
            {
                logger.LogWarning(""Returning Left: {Left}"", left);
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    [Fact]
    public Task NoCodeFixWithoutLoggerInScope() =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left => [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value));
}");

    [Fact]
    public Task NoCodeFixFromStaticMethodWithInstanceLogger() =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    private readonly ILogger<Sample> _logger;

    public Sample(ILogger<Sample> logger) => _logger = logger;

    public static Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left => [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value));
}");

    // A static lambda can't use instance members (CS8821) or capture outer locals and parameters (CS8820).
    [Fact]
    public Task NoCodeFixInStaticLambdaWithInstanceLogger() =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    private readonly ILogger<Sample> _logger;

    public Sample(ILogger<Sample> logger) => _logger = logger;

    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: static left => [|Prelude.Left<Error, int>(left)|],
            Right: static value => Prelude.Right<Error, int>(value));
}");

    [Fact]
    public Task NoCodeFixInStaticLambdaWithOuterParameterLogger() =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    public static Either<Error, int> Handle(Either<Error, int> result, ILogger logger)
        => result.Match(
            Left: static left => [|Prelude.Left<Error, int>(left)|],
            Right: static value => Prelude.Right<Error, int>(value));
}");

    [Fact]
    public Task CodeFixInStaticLambdaUsesStaticLogger() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    private static ILogger Log { get; } = null!;

    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: static left => [|Prelude.Left<Error, int>(left)|],
            Right: static value => Prelude.Right<Error, int>(value));
}",
            Usings + @"
public class Sample
{
    private static ILogger Log { get; } = null!;

    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: static left =>
            {
                Log.LogWarning(""Returning Left: {Left}"", left);
                return Prelude.Left<Error, int>(left);
            },
            Right: static value => Prelude.Right<Error, int>(value));
}");

    // A primary constructor parameter isn't usable from a static member (CS9105).
    [Fact]
    public Task NoCodeFixFromStaticMethodWithPrimaryConstructorLogger() =>
        VerifyNoFixAsync(Usings + @"
public class Sample(ILogger<Sample> logger)
{
    public void Use() => logger.LogInformation(""in use"");

    public static Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left => [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value));
}");

    // A static local function can't capture the outer method's parameters (CS8421).
    [Fact]
    public Task NoCodeFixInStaticLocalFunctionWithOuterParameterLogger() =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILogger logger)
    {
        return Inner(result);

        static Either<Error, int> Inner(Either<Error, int> r) =>
            r.Match(
                Left: left => [|Prelude.Left<Error, int>(left)|],
                Right: value => Prelude.Right<Error, int>(value));
    }
}");

    [Fact]
    public Task CodeFixInStaticLocalFunctionUsesItsOwnParameter() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILogger logger)
    {
        return Inner(result, logger);

        static Either<Error, int> Inner(Either<Error, int> r, ILogger log) =>
            r.Match(
                Left: left => [|Prelude.Left<Error, int>(left)|],
                Right: value => Prelude.Right<Error, int>(value));
    }
}",
            Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILogger logger)
    {
        return Inner(result, logger);

        static Either<Error, int> Inner(Either<Error, int> r, ILogger log) =>
            r.Match(
                Left: left =>
                {
                    log.LogWarning(""Returning Left: {Left}"", left);
                    return Prelude.Left<Error, int>(left);
                },
                Right: value => Prelude.Right<Error, int>(value));
    }
}");

    // A local declared after the lambda is in lookup scope but can't be used there (CS0841);
    // the field declared before it is the usable logger.
    [Fact]
    public Task CodeFixSkipsLoggerLocalDeclaredAfterLambda() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    private readonly ILogger<Sample> _logger;

    public Sample(ILogger<Sample> logger) => _logger = logger;

    public Either<Error, int> Handle(Either<Error, int> result, ILoggerFactory factory)
    {
        var mapped = result.Match(
            Left: left => [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value));
        ILogger later = factory.CreateLogger(""later"");
        later.LogInformation(""done"");
        return mapped;
    }
}",
            Usings + @"
public class Sample
{
    private readonly ILogger<Sample> _logger;

    public Sample(ILogger<Sample> logger) => _logger = logger;

    public Either<Error, int> Handle(Either<Error, int> result, ILoggerFactory factory)
    {
        var mapped = result.Match(
            Left: left =>
            {
                _logger.LogWarning(""Returning Left: {Left}"", left);
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
        ILogger later = factory.CreateLogger(""later"");
        later.LogInformation(""done"");
        return mapped;
    }
}");

    // A lambda in a struct can't use instance members (CS1673) or primary constructor parameters (CS9111).
    [Fact]
    public Task NoCodeFixInStructWithInstanceLogger() =>
        VerifyNoFixAsync(Usings + @"
public struct Sample
{
    private readonly ILogger _logger;

    public Sample(ILogger logger) => _logger = logger;

    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left => [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value));
}");

    [Fact]
    public Task NoCodeFixInStructWithPrimaryConstructorLogger() =>
        VerifyNoFixAsync(Usings + @"
public struct Sample(ILogger logger)
{
    public void Use() => logger.LogInformation(""in use"");

    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left => [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value));
}");

    // A field initializer can't refer to instance members (CS0236).
    [Fact]
    public Task NoCodeFixInFieldInitializerWithInstanceLogger() =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    private readonly ILogger _logger;

    public Sample(ILogger logger) => _logger = logger;

    public ILogger Logger => _logger;

    private readonly System.Func<Either<Error, int>, Either<Error, int>> _handle =
        r => r.Match(
            Left: left => [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value));

    public Either<Error, int> Handle(Either<Error, int> r) => _handle(r);
}");

    // A lambda can't capture an in, ref or out parameter (CS1628).
    [Theory]
    [InlineData("in")]
    [InlineData("ref")]
    public Task NoCodeFixWithByRefLoggerParameter(string refKind) =>
        VerifyNoFixAsync(Usings + @"
public class Sample
{
    public static Either<Error, int> Handle(Either<Error, int> result, " + refKind + @" ILogger logger)
        => result.Match(
            Left: left => [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value));
}");

    [Fact]
    public Task DoesNotReportWhenAcknowledgedAfterArrow() =>
        VerifyNoDiagnosticAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left => // TFP002: the caller logs this failure.
                Prelude.Left<Error, int>(left),
            Right: value => Prelude.Right<Error, int>(value));
}");

    // A comment after the argument's comma belongs to the separator, not the lambda.
    [Fact]
    public Task ReportsWhenCommentIsAfterTheArgument() =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left => [|Prelude.Left<Error, int>(left)|], // TFP002: logged upstream
            Right: value => Prelude.Right<Error, int>(value));
}");

    // A constructor initializer can't refer to instance members (CS0120). The fix moves on to the static logger.
    [Fact]
    public Task CodeFixInConstructorInitializerSkipsInstanceLogger() =>
        VerifyCodeFixAsync(Usings + @"
public class Base
{
    protected Base(Either<Error, int> value) => Value = value;

    public Either<Error, int> Value { get; }
}

public class Sample : Base
{
    private readonly ILogger _logger;

    public Sample(Either<Error, int> result)
        : base(result.Match(
            Left: left => [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value)))
    {
        _logger = Shared;
    }

    public static ILogger Shared { get; set; }

    public ILogger Logger => _logger;
}", Usings + @"
public class Base
{
    protected Base(Either<Error, int> value) => Value = value;

    public Either<Error, int> Value { get; }
}

public class Sample : Base
{
    private readonly ILogger _logger;

    public Sample(Either<Error, int> result)
        : base(result.Match(
            Left: left =>
            {
                Shared.LogWarning(""Returning Left: {Left}"", left);
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value)))
    {
        _logger = Shared;
    }

    public static ILogger Shared { get; set; }

    public ILogger Logger => _logger;
}");

    [Fact]
    public Task NoCodeFixInConstructorInitializerWithOnlyInstanceLogger() =>
        VerifyNoFixAsync(Usings + @"
public class Base
{
    protected Base(Either<Error, int> value) => Value = value;

    public Either<Error, int> Value { get; }
}

public class Sample : Base
{
    public Sample(Either<Error, int> result)
        : base(result.Match(
            Left: left => [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value)))
    {
    }

    public ILogger Logger { get; set; }
}");
}
