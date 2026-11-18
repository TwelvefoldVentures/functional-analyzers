using System.Diagnostics.CodeAnalysis;
using Twelvefold.FunctionalAnalyzers.Analyzers;
using Twelvefold.FunctionalAnalyzers.CodeFixes;
using Twelvefold.FunctionalAnalyzers.Helpers;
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

    private const string Program = @"
public class Sample
{
    public static int Count;
    private readonly ILogger _logger;

    public Sample(ILogger logger) => _logger = logger;
";

    // BS-FX-001 / BS-RS-001: an inactive #if block before the return must not be copied (it would run twice
    // when the symbol is defined), and the log line goes after it, outside the block.
    [Fact]
    public Task CodeFixDoesNotCopyInactiveDirectiveBlock() =>
        VerifyCodeFixAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e =>
            {
#if AUDIT
                Count++;
#endif
                return [|Prelude.Left<Error, int>(e)|];
            },
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e =>
            {
#if AUDIT
                Count++;
#endif
                _logger.LogWarning(""Returning Left: {Left}"", e);
                return Prelude.Left<Error, int>(e);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // BS2-RS-002: turning an expression body into a block moves the body, and a directive in front of it would
    // be left behind or lost: an #if block for another configuration, a #pragma, #nullable or #line.
    [Theory]
    [InlineData("#if AUDIT\n                Count++ > 100 ? Prelude.Left<Error, int>(Error.New(\"audited\")) :\n#endif", "")]
    [InlineData("#pragma warning disable CS0618", "")]
    [InlineData("#nullable disable", "")]
    [InlineData("#line 500", "")]
    [InlineData("#region failure", "#endregion\n")]
    public Task NoCodeFixWhenADirectiveSitsBeforeAnExpressionBody(string directive, string closing) =>
        VerifyNoFixAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e =>
" + directive + @"
                [|Prelude.Left<Error, int>(e)|],
            Right: value => Prelude.Right<Error, int>(value));
" + closing + "}");

    // The same rule for a directive anywhere in the lambda that becomes a block.
    [Fact]
    public Task NoCodeFixWhenADirectiveSitsInsideAnExpressionBody() =>
        VerifyNoFixAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e => [|Prelude.Left<Error, int>(
#if AUDIT
                Error.New(""audited"")
#else
                e
#endif
                )|],
            Right: value => Prelude.Right<Error, int>(value));
}");

    // A directive before the Match call, or after the lambda, isn't part of the lambda.
    [Fact]
    public Task CodeFixKeepsDirectivesAroundAnExpressionLambda() =>
        VerifyCodeFixAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
    {
#if AUDIT
        Count++;
#endif
        return result.Match(
            Left: e => [|Prelude.Left<Error, int>(e)|],
#pragma warning disable CS0168
            Right: value => Prelude.Right<Error, int>(value));
#pragma warning restore CS0168
    }
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
    {
#if AUDIT
        Count++;
#endif
        return result.Match(
            Left: e =>
            {
                _logger.LogWarning(""Returning Left: {Left}"", e);
                return Prelude.Left<Error, int>(e);
            },
#pragma warning disable CS0168
            Right: value => Prelude.Right<Error, int>(value));
#pragma warning restore CS0168
    }
}");

    // BS-RS-006: comments around the return stay once, on the return.
    [Fact]
    public Task CodeFixDoesNotCopyCommentsAroundReturn() =>
        VerifyCodeFixAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e =>
            {
                // Hand it to the caller.
                return [|Prelude.Left<Error, int>(e)|]; // see ADR-12
            },
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e =>
            {
                _logger.LogWarning(""Returning Left: {Left}"", e);
                // Hand it to the caller.
                return Prelude.Left<Error, int>(e); // see ADR-12
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // BS-FX-011: a comment after => survives the switch to a block body.
    [Fact]
    public Task CodeFixKeepsCommentAfterArrow() =>
        VerifyCodeFixAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left => /* keep this note */ [|Prelude.Left<Error, int>(left)|], // and this one
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left => /* keep this note */
            {
                _logger.LogWarning(""Returning Left: {Left}"", left);
                return Prelude.Left<Error, int>(left);
            }, // and this one
            Right: value => Prelude.Right<Error, int>(value));
}");

    // BS-FX-007: LogWarning on a null logger throws ArgumentNullException, so a maybe-null logger isn't used.
    [Fact]
    public Task NoCodeFixWithOnlyNullableLogger() =>
        VerifyNoFixAsync(Usings + @"
#nullable enable
public class Sample
{
    private readonly ILogger? _logger;

    public Sample(ILogger? logger = null) => _logger = logger;

    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left => [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value));
}");

    // BS-FX-008 / BS-UX-002: in the Right handler the parameter is the success value; don't log it as the Left.
    [Fact]
    public Task CodeFixDoesNotLogRightValue() =>
        VerifyCodeFixAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Right: value => [|Prelude.Left<Error, int>(Error.New(""locked""))|],
            Left: e => Prelude.Right<Error, int>(0));
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Right: value =>
            {
                _logger.LogWarning(""Returning Left"");
                return Prelude.Left<Error, int>(Error.New(""locked""));
            },
            Left: e => Prelude.Right<Error, int>(0));
}");

    [Fact]
    public void MessageDoesNotAssumeLeftBranch() =>
        Assert.Equal(
            "Log before returning Left from Match",
            DiagnosticDescriptors.MatchWithoutLogging.MessageFormat.ToString(System.Globalization.CultureInfo.InvariantCulture));

    // BS-FX-014: an escaped keyword parameter stays escaped in the log call.
    [Fact]
    public Task CodeFixLogsEscapedKeywordParameter() =>
        VerifyCodeFixAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: @event => [|Prelude.Left<Error, int>(@event)|],
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: @event =>
            {
                _logger.LogWarning(""Returning Left: {Left}"", @event);
                return Prelude.Left<Error, int>(@event);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // BS-FX-013: the using goes where the file keeps its usings, below the file header.
    [Fact]
    public Task CodeFixAddsUsingInsideNamespaceBelowHeader() =>
        VerifyCodeFixAsync(
            @"// Copyright (c) Example. All rights reserved.
namespace Sample
{
    using LanguageExt;
    using LanguageExt.Common;

    public class C
    {
        private readonly Microsoft.Extensions.Logging.ILogger _logger;

        public C(Microsoft.Extensions.Logging.ILogger logger) => _logger = logger;

        public Either<Error, int> Handle(Either<Error, int> result)
            => result.Match(
                Left: left => [|Prelude.Left<Error, int>(left)|],
                Right: value => Prelude.Right<Error, int>(value));
    }
}",
            @"// Copyright (c) Example. All rights reserved.
namespace Sample
{
    using LanguageExt;
    using LanguageExt.Common;
    using Microsoft.Extensions.Logging;

    public class C
    {
        private readonly Microsoft.Extensions.Logging.ILogger _logger;

        public C(Microsoft.Extensions.Logging.ILogger logger) => _logger = logger;

        public Either<Error, int> Handle(Either<Error, int> result)
            => result.Match(
                Left: left =>
                {
                    _logger.LogWarning(""Returning Left: {Left}"", left);
                    return Prelude.Left<Error, int>(left);
                },
                Right: value => Prelude.Right<Error, int>(value));
    }
}");

    [Fact]
    public Task CodeFixAddsUsingBelowHeaderWhenFileHasNoUsings() =>
        VerifyCodeFixAsync(
            @"// Copyright (c) Example. All rights reserved.
public class C
{
    private readonly Microsoft.Extensions.Logging.ILogger _logger;

    public C(Microsoft.Extensions.Logging.ILogger logger) => _logger = logger;

    public LanguageExt.Either<string, int> Handle(LanguageExt.Either<string, int> result)
        => result.Match(
            Left: left => [|LanguageExt.Prelude.Left<string, int>(left)|],
            Right: value => LanguageExt.Prelude.Right<string, int>(value));
}",
            @"// Copyright (c) Example. All rights reserved.
using Microsoft.Extensions.Logging;

public class C
{
    private readonly Microsoft.Extensions.Logging.ILogger _logger;

    public C(Microsoft.Extensions.Logging.ILogger logger) => _logger = logger;

    public LanguageExt.Either<string, int> Handle(LanguageExt.Either<string, int> result)
        => result.Match(
            Left: left =>
            {
                _logger.LogWarning(""Returning Left: {Left}"", left);
                return LanguageExt.Prelude.Left<string, int>(left);
            },
            Right: value => LanguageExt.Prelude.Right<string, int>(value));
}");

    // BS-FX-012: new lines use the document's line endings.
    [Fact]
    public Task CodeFixUsesDocumentLineEndings() =>
        VerifyCodeFixAsync(
            Crlf(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left => [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value));
}"),
            Crlf(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left =>
            {
                _logger.LogWarning(""Returning Left: {Left}"", left);
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}"));

    [Fact]
    public Task CodeFixInBlockUsesDocumentLineEndings() =>
        VerifyCodeFixAsync(
            Crlf(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left =>
            {
                return [|Prelude.Left<Error, int>(left)|];
            },
            Right: value => Prelude.Right<Error, int>(value));
}"),
            Crlf(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left =>
            {
                _logger.LogWarning(""Returning Left: {Left}"", left);
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}"));

    private const string KeywordLogger = @"
public class Sample
{
    private readonly ILogger @event;

    public Sample(ILogger logger) => @event = logger;
";

    // BS2-FX-007: a logger named with a keyword stays escaped in the call. Unescaped, the call didn't parse and
    // the fix left an empty line behind.
    [Fact]
    public Task CodeFixEscapesKeywordLoggerName() =>
        VerifyCodeFixAsync(
            Usings + KeywordLogger + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e => [|Prelude.Left<Error, int>(e)|],
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + KeywordLogger + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e =>
            {
                @event.LogWarning(""Returning Left: {Left}"", e);
                return Prelude.Left<Error, int>(e);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    [Fact]
    public Task CodeFixEscapesKeywordLoggerNameInBlock() =>
        VerifyCodeFixAsync(
            Usings + KeywordLogger + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e =>
            {
                return [|Prelude.Left<Error, int>(e)|];
            },
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + KeywordLogger + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e =>
            {
                @event.LogWarning(""Returning Left: {Left}"", e);
                return Prelude.Left<Error, int>(e);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    [Fact]
    public async Task CodeFixTitleNamesKeywordLoggerAsWritten()
    {
        var actions = await FixAllVerifier<MatchWithoutLoggingAnalyzer, MatchWithoutLoggingCodeFixProvider>.GetOfferedActionsAsync(
            Usings + KeywordLogger + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e => Prelude.Left<Error, int>(e),
            Right: value => Prelude.Right<Error, int>(value));
}").ConfigureAwait(true);

        Assert.Equal("Log with '@event' before returning Left", Assert.Single(actions).Title);
    }

    // BS2-FX-008 / BS2-CF-001: with nullable analysis on, every "var" local has an annotated type, so the
    // annotation says nothing. What counts is whether the logger can be null where the lambda is written.
    [Theory]
    [InlineData("#nullable enable")]
    [InlineData("#nullable enable warnings")]
    [InlineData("#nullable enable annotations")]
    [InlineData("#nullable disable")]
    public Task CodeFixUsesVarLoggerLocal(string nullable) =>
        VerifyCodeFixAsync(
            Usings + nullable + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILoggerFactory factory)
    {
        var logger = factory.CreateLogger(""Sample"");
        return result.Match(
            Left: e => [|Prelude.Left<Error, int>(e)|],
            Right: value => Prelude.Right<Error, int>(value));
    }
}",
            Usings + nullable + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILoggerFactory factory)
    {
        var logger = factory.CreateLogger(""Sample"");
        return result.Match(
            Left: e =>
            {
                logger.LogWarning(""Returning Left: {Left}"", e);
                return Prelude.Left<Error, int>(e);
            },
            Right: value => Prelude.Right<Error, int>(value));
    }
}");

    // The local the user just created wins over the field, as the docs say (locals first).
    [Fact]
    public Task CodeFixPrefersVarLoggerLocalOverField() =>
        VerifyCodeFixAsync(
            Usings + "#nullable enable" + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result, ILoggerFactory factory)
    {
        var logger = factory.CreateLogger(""Sample"");
        return result.Match(
            Left: e => [|Prelude.Left<Error, int>(e)|],
            Right: value => Prelude.Right<Error, int>(value));
    }
}",
            Usings + "#nullable enable" + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result, ILoggerFactory factory)
    {
        var logger = factory.CreateLogger(""Sample"");
        return result.Match(
            Left: e =>
            {
                logger.LogWarning(""Returning Left: {Left}"", e);
                return Prelude.Left<Error, int>(e);
            },
            Right: value => Prelude.Right<Error, int>(value));
    }
}");

    // A logger that may be null where the lambda is written still isn't used, however it is declared.
    [Theory]
    [InlineData("var logger = enabled ? factory.CreateLogger(\"Sample\") : null;")]
    [InlineData("ILogger? logger = enabled ? factory.CreateLogger(\"Sample\") : null;")]
    public Task NoCodeFixWithLoggerLocalThatMayBeNull(string declaration) =>
        VerifyNoFixAsync(Usings + @"
#nullable enable
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILoggerFactory factory, bool enabled)
    {
        " + declaration + @"
        return result.Match(
            Left: e => [|Prelude.Left<Error, int>(e)|],
            Right: value => Prelude.Right<Error, int>(value));
    }
}");

    // Where nullable warnings are off the compiler tracks nothing, so the declaration decides.
    [Theory]
    [InlineData("#nullable enable annotations")]
    [InlineData("#nullable disable")]
    public Task NoCodeFixWithLoggerDeclaredNullableWhereNothingIsTracked(string nullable) =>
        AnalyzerVerifier<MatchWithoutLoggingAnalyzer, MatchWithoutLoggingCodeFixProvider>.VerifyNoFixAsync(
            Usings + nullable + @"
public class Sample
{
    private readonly ILogger? _logger;

    public Sample(ILogger? logger = null) => _logger = logger;

    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left => [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value));
}",
            allowedCompilerDiagnostics: ["CS8632"]);

    // And a logger declared nullable is used once the compiler knows it is set.
    [Fact]
    public Task CodeFixUsesNullableLoggerAfterNullCheck() =>
        VerifyCodeFixAsync(
            Usings + @"
#nullable enable
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILogger? logger)
    {
        if (logger is null)
        {
            return result;
        }

        return result.Match(
            Left: e => [|Prelude.Left<Error, int>(e)|],
            Right: value => Prelude.Right<Error, int>(value));
    }
}",
            Usings + @"
#nullable enable
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILogger? logger)
    {
        if (logger is null)
        {
            return result;
        }

        return result.Match(
            Left: e =>
            {
                logger.LogWarning(""Returning Left: {Left}"", e);
                return Prelude.Left<Error, int>(e);
            },
            Right: value => Prelude.Right<Error, int>(value));
    }
}");

    private const string TwoSpaceSource = @"
namespace App {
  public class Probe {
    private readonly ILogger _log;

    public Probe(ILogger log) {
      _log = log;
    }

    public Either<Error, int> Handle(Either<Error, int> input) {
      return input.Match(Right: r => r, Left: e => [|Prelude.Left<Error, int>(e)|]);
    }
  }
}";

    private static string TwoSpaceFixed(string block) => @"
namespace App {
  public class Probe {
    private readonly ILogger _log;

    public Probe(ILogger log) {
      _log = log;
    }

    public Either<Error, int> Handle(Either<Error, int> input) {
      return input.Match(Right: r => r, Left: e =>" + block + @");
    }
  }
}";

    private static Task VerifyCodeFixWithConfigAsync(string source, string fixedSource, params (string Key, string Value)[] config) =>
        AnalyzerVerifier<MatchWithoutLoggingAnalyzer, MatchWithoutLoggingCodeFixProvider>.VerifyCodeFixWithConfigAsync(source, fixedSource, config);

    // BS2-CF-002: the block is laid out by hand, so it has to read the project's formatting settings itself.
    // Otherwise the fixed code fails IDE0055 and "dotnet format --verify-no-changes".
    [Fact]
    public Task CodeFixFollowsEditorConfigIndentAndBraceStyle() =>
        VerifyCodeFixWithConfigAsync(
            Usings + TwoSpaceSource,
            Usings + TwoSpaceFixed(@" {
        _log.LogWarning(""Returning Left: {Left}"", e);
        return Prelude.Left<Error, int>(e);
      }"),
            ("indent_style", "space"),
            ("indent_size", "2"),
            ("csharp_new_line_before_open_brace", "none"));

    // With no settings, the indentation step is the document's own (two spaces here), and the brace gets its own
    // line, which is the C# default.
    [Fact]
    public Task CodeFixFollowsTheDocumentsIndentationWithoutEditorConfig() =>
        VerifyCodeFixAsync(
            Usings + TwoSpaceSource,
            Usings + TwoSpaceFixed(@"
      {
        _log.LogWarning(""Returning Left: {Left}"", e);
        return Prelude.Left<Error, int>(e);
      }"));

    // csharp_new_line_before_open_brace lists the constructs whose brace goes on a new line, or "all" or "none".
    [Theory]
    [InlineData("all", true)]
    [InlineData("lambdas", true)]
    [InlineData("methods, lambdas, types", true)]
    [InlineData("none", false)]
    [InlineData("methods, types", false)]
    // BS3-RS-007: "all" wins wherever it stands in the list, as in Roslyn's own formatter.
    [InlineData("none, all", true)]
    public Task CodeFixPutsTheBraceWhereEditorConfigSays(string newLineBeforeOpenBrace, bool ownLine) =>
        VerifyCodeFixWithConfigAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e => [|Prelude.Left<Error, int>(e)|],
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e =>" + (ownLine ? "\n            {" : " {") + @"
                _logger.LogWarning(""Returning Left: {Left}"", e);
                return Prelude.Left<Error, int>(e);
            },
            Right: value => Prelude.Right<Error, int>(value));
}",
            ("csharp_new_line_before_open_brace", newLineBeforeOpenBrace));

    // A comment after "=>" stays on that line, behind the brace when the brace shares the line.
    [Fact]
    public Task CodeFixKeepsCommentAfterArrowBehindSameLineBrace() =>
        VerifyCodeFixWithConfigAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e => // handed on
                [|Prelude.Left<Error, int>(e)|],
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e => { // handed on
                _logger.LogWarning(""Returning Left: {Left}"", e);
                return Prelude.Left<Error, int>(e);
            },
            Right: value => Prelude.Right<Error, int>(value));
}",
            ("csharp_new_line_before_open_brace", "none"));

    // indent_size and indent_style win over what the file happens to use.
    [Theory]
    [InlineData("indent_size", "2", "              ")]
    [InlineData("indent_size", "8", "                    ")]
    [InlineData("indent_style", "tab", "            \t")]
    public Task CodeFixIndentsByEditorConfig(string key, string value, string inner) =>
        VerifyCodeFixWithConfigAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e => [|Prelude.Left<Error, int>(e)|],
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e =>
            {
" + inner + @"_logger.LogWarning(""Returning Left: {Left}"", e);
" + inner + @"return Prelude.Left<Error, int>(e);
            },
            Right: value => Prelude.Right<Error, int>(value));
}",
            (key, value));

    // end_of_line wins over the document's own line endings for the lines the fix adds.
    [Fact]
    public Task CodeFixUsesEditorConfigEndOfLine() =>
        VerifyCodeFixWithConfigAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e => [|Prelude.Left<Error, int>(e)|],
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e =>" + "\r\n            {\r\n" + @"                _logger.LogWarning(""Returning Left: {Left}"", e);" + "\r\n" + @"                return Prelude.Left<Error, int>(e);" + "\r\n" + @"            },
            Right: value => Prelude.Right<Error, int>(value));
}",
            ("end_of_line", "crlf"));

    // BS2-FX-010: applied the way a host applies it (with its clean-up pass), a CRLF file indented with tabs
    // keeps CRLF and tabs on every line of the new block.
    [Fact]
    public Task AppliedFixKeepsCrlfAndTabs() =>
        FixAllVerifier<MatchWithoutLoggingAnalyzer, MatchWithoutLoggingCodeFixProvider>.VerifyAppliedFixAsync(
            Crlf(Usings + @"
public class Sample
{
	private readonly ILogger _logger;

	public Sample(ILogger logger) => _logger = logger;

	public Either<Error, int> Handle(Either<Error, int> result) =>
		result.Match(
			Left: e => Prelude.Left<Error, int>(e), // note
			Right: value => Prelude.Right<Error, int>(value));
}"),
            Crlf(Usings + @"
public class Sample
{
	private readonly ILogger _logger;

	public Sample(ILogger logger) => _logger = logger;

	public Either<Error, int> Handle(Either<Error, int> result) =>
		result.Match(
			Left: e =>
			{
				_logger.LogWarning(""Returning Left: {Left}"", e);
				return Prelude.Left<Error, int>(e);
			}, // note
			Right: value => Prelude.Right<Error, int>(value));
}"));

    private const string NoUsingsMembers = @"public sealed class Service
{
    private readonly Microsoft.Extensions.Logging.ILogger _logger;

    public Service(Microsoft.Extensions.Logging.ILogger logger) => _logger = logger;

    public LanguageExt.Either<string, int> Handle(LanguageExt.Either<string, int> input) =>
        input.Match(Right: r => r, Left: e => [|LanguageExt.Prelude.Left<string, int>(e)|]);
}";

    private const string NoUsingsMembersFixed = @"public sealed class Service
{
    private readonly Microsoft.Extensions.Logging.ILogger _logger;

    public Service(Microsoft.Extensions.Logging.ILogger logger) => _logger = logger;

    public LanguageExt.Either<string, int> Handle(LanguageExt.Either<string, int> input) =>
        input.Match(Right: r => r, Left: e =>
        {
            _logger.LogWarning(""Returning Left: {Left}"", e);
            return LanguageExt.Prelude.Left<string, int>(e);
        });
}";

    private static string Indented(string source) =>
        string.Join("\n", source.Split('\n').Select(line => line.Length == 0 ? line : "    " + line));

    // BS2-CF-006: in a file with no usings to follow, csharp_using_directive_placement decides where the new one
    // goes (IDE0065 otherwise). The value can carry a severity suffix.
    [Theory]
    [InlineData("inside_namespace")]
    [InlineData("inside_namespace:warning")]
    public Task CodeFixAddsUsingInsideNamespaceWhenEditorConfigSaysSo(string placement) =>
        VerifyCodeFixWithConfigAsync(
            @"// Copyright (c) Probe.
namespace App
{
" + Indented(NoUsingsMembers) + @"
}",
            @"// Copyright (c) Probe.
namespace App
{
    using Microsoft.Extensions.Logging;

" + Indented(NoUsingsMembersFixed) + @"
}",
            ("csharp_using_directive_placement", placement));

    [Fact]
    public Task CodeFixAddsUsingInsideFileScopedNamespaceWhenEditorConfigSaysSo() =>
        VerifyCodeFixWithConfigAsync(
            @"// Copyright (c) Probe.
namespace App;

" + NoUsingsMembers,
            @"// Copyright (c) Probe.
namespace App;

using Microsoft.Extensions.Logging;

" + NoUsingsMembersFixed,
            ("csharp_using_directive_placement", "inside_namespace"));

    // Outside is the default, and the only choice in a file without a namespace.
    [Theory]
    [InlineData("outside_namespace", "namespace App;\n\n")]
    [InlineData("inside_namespace", "")]
    public Task CodeFixAddsUsingAtTheTopOtherwise(string placement, string namespaceLine) =>
        VerifyCodeFixWithConfigAsync(
            namespaceLine + NoUsingsMembers,
            "using Microsoft.Extensions.Logging;\n\n" + namespaceLine + NoUsingsMembersFixed,
            ("csharp_using_directive_placement", placement));

    private static string Crlf(string source) => source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);

    // A return that doesn't start its line gets the log call on the same line.
    [Fact]
    public Task CodeFixInSingleLineBlockStaysOnOneLine() =>
        VerifyCodeFixAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e => { Count++; return [|Prelude.Left<Error, int>(e)|]; },
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e => { Count++; _logger.LogWarning(""Returning Left: {Left}"", e); return Prelude.Left<Error, int>(e); },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // PR #9 review: with the #if active, the #endif is the return's trivia; the log line must go after it,
    // not inside the block, or logging would depend on the build configuration.
    [Fact]
    public Task CodeFixPutsLogAfterActiveDirectiveBlock() =>
        VerifyCodeFixAsync(
            "#define AUDIT\n" + Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e =>
            {
#if AUDIT
                Count++;
#endif
                return [|Prelude.Left<Error, int>(e)|];
            },
            Right: value => Prelude.Right<Error, int>(value));
}",
            "#define AUDIT\n" + Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e =>
            {
#if AUDIT
                Count++;
#endif
                _logger.LogWarning(""Returning Left: {Left}"", e);
                return Prelude.Left<Error, int>(e);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // PR #9 review: a comment on its own line between => and the body survives.
    [Fact]
    public Task CodeFixKeepsCommentBeforeExpressionBody() =>
        VerifyCodeFixAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left =>
                // the caller reports it
                [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left =>
            {
                _logger.LogWarning(""Returning Left: {Left}"", left);
                // the caller reports it
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // PR #9 review: positional handlers. v4 orders Either.Match as (Right, Left), v5 as (Left, Right); the fix finds
    // the failure handler through the parameter, so it logs the error in both.
#if LANGUAGEEXT_V4
    private const string PositionalMatch = "result.Match(value => Prelude.Right<Error, int>(value), e => [|Prelude.Left<Error, int>(e)|])";
    private const string PositionalMatchFixed = @"result.Match(value => Prelude.Right<Error, int>(value), e =>
        {
            _logger.LogWarning(""Returning Left: {Left}"", e);
            return Prelude.Left<Error, int>(e);
        })";
#else
    private const string PositionalMatch = "result.Match(e => [|Prelude.Left<Error, int>(e)|], value => Prelude.Right<Error, int>(value))";
    private const string PositionalMatchFixed = @"result.Match(e =>
        {
            _logger.LogWarning(""Returning Left: {Left}"", e);
            return Prelude.Left<Error, int>(e);
        }, value => Prelude.Right<Error, int>(value))";
#endif

    [Fact]
    public Task CodeFixLogsErrorFromPositionalFailureHandler() =>
        VerifyCodeFixAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => " + PositionalMatch + @";
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => " + PositionalMatchFixed + @";
}");

    // The Fail handler of Fin.Match is a failure handler too: its parameter is the Error.
    [Fact]
    public Task CodeFixLogsErrorFromFinFailHandler() =>
        VerifyCodeFixAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Fin<int> result)
        => result.Match(
            Succ: value => Prelude.Right<Error, int>(value),
            Fail: e => [|Prelude.Left<Error, int>(e)|]);
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Fin<int> result)
        => result.Match(
            Succ: value => Prelude.Right<Error, int>(value),
            Fail: e =>
            {
                _logger.LogWarning(""Returning Left: {Left}"", e);
                return Prelude.Left<Error, int>(e);
            });
}");

    // PR #9 review: the new using goes after the last using outside any #if group. Appending after a using inside
    // an active group would make the logging extension exist only in that configuration.
    [Fact]
    public Task CodeFixAddsUsingOutsideConditionalUsingGroup() =>
        VerifyCodeFixAsync(
            @"#define EXTRA
using LanguageExt;
using LanguageExt.Common;
#if EXTRA
using System.Text;
#endif

public class C
{
    private readonly Microsoft.Extensions.Logging.ILogger _logger;

    public C(Microsoft.Extensions.Logging.ILogger logger) => _logger = logger;

    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left => [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value));
}",
            @"#define EXTRA
using LanguageExt;
using LanguageExt.Common;
using Microsoft.Extensions.Logging;
#if EXTRA
using System.Text;
#endif

public class C
{
    private readonly Microsoft.Extensions.Logging.ILogger _logger;

    public C(Microsoft.Extensions.Logging.ILogger logger) => _logger = logger;

    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left =>
            {
                _logger.LogWarning(""Returning Left: {Left}"", left);
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // PR #9 review: a doc comment on the first type stays on the type, not above the new using (CS1587).
    [Fact]
    public Task CodeFixKeepsDocCommentOnFirstType() =>
        VerifyCodeFixAsync(
            @"// Copyright (c) Example. All rights reserved.
/// <summary>Sample.</summary>
public class C
{
    private readonly Microsoft.Extensions.Logging.ILogger _logger;

    public C(Microsoft.Extensions.Logging.ILogger logger) => _logger = logger;

    public LanguageExt.Either<string, int> Handle(LanguageExt.Either<string, int> result)
        => result.Match(
            Left: left => [|LanguageExt.Prelude.Left<string, int>(left)|],
            Right: value => LanguageExt.Prelude.Right<string, int>(value));
}",
            @"// Copyright (c) Example. All rights reserved.
using Microsoft.Extensions.Logging;

/// <summary>Sample.</summary>
public class C
{
    private readonly Microsoft.Extensions.Logging.ILogger _logger;

    public C(Microsoft.Extensions.Logging.ILogger logger) => _logger = logger;

    public LanguageExt.Either<string, int> Handle(LanguageExt.Either<string, int> result)
        => result.Match(
            Left: left =>
            {
                _logger.LogWarning(""Returning Left: {Left}"", left);
                return LanguageExt.Prelude.Left<string, int>(left);
            },
            Right: value => LanguageExt.Prelude.Right<string, int>(value));
}");

    // BS-FN-003: a namespace that only starts with "LanguageExt" isn't LanguageExt.
    [Fact]
    public Task DoesNotReportLeftFromLookalikeNamespace() =>
        VerifyNoDiagnosticAsync(Usings + @"
namespace LanguageExtras
{
    public static class Helpers
    {
        public static Either<Error, int> Left(Error e) => Prelude.Right<Error, int>(0);
    }
}

public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e => LanguageExtras.Helpers.Left(e),
            Right: value => Prelude.Right<Error, int>(value));
}");

    // BS-FN-003: the same boundary for logging: a LogWarning from Microsoft.Extensions.LoggingFake isn't logging.
    [Fact]
    public Task LoggingFromLookalikeNamespaceDoesNotCount() =>
        VerifyDiagnosticAsync(Usings + @"
namespace Microsoft.Extensions.LoggingFake
{
    public static class Fake
    {
        public static void LogWarning(string message) { }
    }
}

public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e =>
            {
                Microsoft.Extensions.LoggingFake.Fake.LogWarning(""x"");
                return [|Prelude.Left<Error, int>(e)|];
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // BS-FN-006 / BS-UX-003: a Left returned through ?:, switch, parentheses or a cast is still returned.
    [Theory]
    [InlineData("e => e.Code > 0 ? [|Prelude.Left<Error, int>(e)|] : Prelude.Right<Error, int>(0)")]
    [InlineData("e => e.Code switch { 1 => [|Prelude.Left<Error, int>(e)|], _ => Prelude.Right<Error, int>(0) }")]
    [InlineData("e => ([|Prelude.Left<Error, int>(e)|])")]
    [InlineData("e => (Either<Error, int>)[|Prelude.Left<Error, int>(e)|]")]
    [InlineData("e => { return e.Code > 0 ? [|Prelude.Left<Error, int>(e)|] : Prelude.Right<Error, int>(0); }")]
    [InlineData("(e => [|Prelude.Left<Error, int>(e)|])")]
    [InlineData("(System.Func<Error, Either<Error, int>>)(e => [|Prelude.Left<Error, int>(e)|])")]
    public Task ReportsLeftReturnedThroughAnExpression(string handler) =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: " + handler + @",
            Right: value => Prelude.Right<Error, int>(value));
}");

    // A log line before a ?: would also run when the Right branch is taken, so the fix stays out.
    [Fact]
    public Task NoCodeFixWhenLeftIsOneBranchOfTheResult() =>
        VerifyNoFixAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e => e.Code > 0 ? [|Prelude.Left<Error, int>(e)|] : Prelude.Right<Error, int>(0),
            Right: value => Prelude.Right<Error, int>(value));
}");

    // Parentheses around the Left are fine: it is still the whole result.
    [Fact]
    public Task CodeFixWhenLeftIsParenthesized() =>
        VerifyCodeFixAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e => ([|Prelude.Left<Error, int>(e)|]),
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e =>
            {
                _logger.LogWarning(""Returning Left: {Left}"", e);
                return (Prelude.Left<Error, int>(e));
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // A parenthesized lambda passed as Left: is still the failure handler, so its parameter is logged.
    [Fact]
    public Task CodeFixLogsParameterOfParenthesizedFailureHandler() =>
        VerifyCodeFixAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: (e => [|Prelude.Left<Error, int>(e)|]),
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: (e =>
            {
                _logger.LogWarning(""Returning Left: {Left}"", e);
                return Prelude.Left<Error, int>(e);
            }),
            Right: value => Prelude.Right<Error, int>(value));
}");

#if LANGUAGEEXT_V5
    // BS-FN-007: in v5, Either<L, R>.Left is a nested type; constructing it returns a Left.
    [Fact]
    public Task ReportsConstructedV5Left() =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: e => [|new Either<Error, int>.Left(e)|],
            Right: value => Prelude.Right<Error, int>(value));
}");
#endif

    // BS2-UX-001: a comment on the line above the argument belongs to it, wherever the argument sits in the call
    // and whether or not it starts with a "Left:" name.
    [Theory]
    [InlineData(@"
            Right: value => Prelude.Right<Error, int>(value),
            // TFP002: the caller logs this failure.
            Left: left => Prelude.Left<Error, int>(left)")]
    [InlineData(@"
            // TFP002: the caller logs this failure.
            Left: left => Prelude.Left<Error, int>(left),
            Right: value => Prelude.Right<Error, int>(value)")]
    [InlineData(@"
            Right: value => Prelude.Right<Error, int>(value),
            // TFP002: the caller logs this failure.
            Left: (left => Prelude.Left<Error, int>(left))")]
#if LANGUAGEEXT_V4
    // v4's Match takes Right first, so a lambda passed by position for Left is the second argument.
    [InlineData(@"
            value => Prelude.Right<Error, int>(value),
            // TFP002: the caller logs this failure.
            left => Prelude.Left<Error, int>(left)")]
#else
    [InlineData(@"
            // TFP002: the caller logs this failure.
            left => Prelude.Left<Error, int>(left),
            value => Prelude.Right<Error, int>(value)")]
#endif
    public Task DoesNotReportWhenAcknowledgedOnTheLineAboveTheArgument(string arguments) =>
        VerifyNoDiagnosticAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(" + arguments + @");
}");

    // A comment above another argument is about that argument. A comment at the end of a line, after a comma or
    // the opening parenthesis, is in front of nothing: read as "about the next argument" it would silence a
    // handler the author never looked at (PR #15 review, owner call).
    [Theory]
    [InlineData(@"
            // TFP002: about the Right handler.
            Right: value => Prelude.Right<Error, int>(value),
            Left: left => [|Prelude.Left<Error, int>(left)|]")]
    [InlineData(@"
            Left: left => [|Prelude.Left<Error, int>(left)|], // TFP002: logged upstream.
            Right: value => Prelude.Right<Error, int>(value)")]
    [InlineData(@"
            Left: left => [|Prelude.Left<Error, int>(left)|],
            // TFP002: about the Right handler.
            Right: value => Prelude.Right<Error, int>(value)")]
    [InlineData(@"
            Right: value => Prelude.Right<Error, int>(value), // TFP002: the caller logs this failure.
            Left: left => [|Prelude.Left<Error, int>(left)|]")]
    [InlineData(@" // TFP002: the caller logs this failure.
            Left: left => [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value)")]
    [InlineData(@"
            Left: left => Prelude.Right<Error, int>(0), // TFP002: logged upstream.
            Right: value => [|Prelude.Left<Error, int>(Error.New(""stale""))|]")]
#if LANGUAGEEXT_V4
    [InlineData(@"
            value => Prelude.Right<Error, int>(value), // TFP002: the caller logs this failure.
            left => [|Prelude.Left<Error, int>(left)|]")]
#else
    [InlineData(@" // TFP002: the caller logs this failure.
            left => [|Prelude.Left<Error, int>(left)|],
            value => Prelude.Right<Error, int>(value)")]
#endif
    public Task ReportsWhenTheCommentIsNotOnTheLineAboveTheArgument(string arguments) =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(" + arguments + @");
}");

    // BS2-FN-007: "delegate (Error e) { … }" is a function passed to Match like any lambda.
    [Theory]
    [InlineData("delegate (Error error) { return [|Prelude.Left<Error, int>(error)|]; }")]
    [InlineData("delegate { return [|Prelude.Left<Error, int>(Error.New(\"failed\"))|]; }")]
    [InlineData("(delegate (Error error) { return [|Prelude.Left<Error, int>(error)|]; })")]
    public Task ReportsAnonymousMethodReturningLeft(string handler) =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: " + handler + @",
            Right: value => Prelude.Right<Error, int>(value));
}");

    [Theory]
    [InlineData("delegate (Error error) { logger.LogWarning(\"Failed: {Error}\", error); return Prelude.Left<Error, int>(error); }")]
    [InlineData("delegate (Error error) { /* no log */ return Prelude.Left<Error, int>(error); // TFP002: the caller logs this failure.\n }")]
    [InlineData("delegate (Error error) { return Prelude.Right<Error, int>(0); }")]
    public Task DoesNotReportAnonymousMethodThatLogsOrReturnsRight(string handler) =>
        VerifyNoDiagnosticAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILogger logger)
        => result.Match(
            Left: " + handler + @",
            Right: value => Prelude.Right<Error, int>(value));
}");

    [Fact]
    public Task CodeFixLogsInsideAnonymousMethod() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILogger logger)
        => result.Match(
            Left: delegate (Error error)
            {
                return [|Prelude.Left<Error, int>(error)|];
            },
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILogger logger)
        => result.Match(
            Left: delegate (Error error)
            {
                logger.LogWarning(""Returning Left: {Left}"", error);
                return Prelude.Left<Error, int>(error);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // "delegate { … }" has no parameter to log.
    [Fact]
    public Task CodeFixLogsInsideAnonymousMethodWithoutParameters() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILogger logger)
        => result.Match(
            Left: delegate
            {
                return [|Prelude.Left<Error, int>(Error.New(""failed""))|];
            },
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILogger logger)
        => result.Match(
            Left: delegate
            {
                logger.LogWarning(""Returning Left"");
                return Prelude.Left<Error, int>(Error.New(""failed""));
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // An anonymous method inside a lambda: the fix edits the function the Left is returned from, not the lambda
    // around it.
    [Fact]
    public Task CodeFixLogsInsideAnonymousMethodNestedInLambda() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    public System.Func<Either<Error, int>> Handle(Either<Error, int> result, ILogger logger)
        => () => result.Match(
            Left: delegate (Error error)
            {
                return [|Prelude.Left<Error, int>(error)|];
            },
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + @"
public class Sample
{
    public System.Func<Either<Error, int>> Handle(Either<Error, int> result, ILogger logger)
        => () => result.Match(
            Left: delegate (Error error)
            {
                logger.LogWarning(""Returning Left: {Left}"", error);
                return Prelude.Left<Error, int>(error);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // BS2-CF-005: a method the logging source generator implements is a log call, whatever it is named. The second
    // half of each partial method is what the generator writes.
    [Theory]
    [InlineData("ILogger logger, Error error", "Log.OrderFailed(logger, left);")]
    [InlineData("this ILogger logger, Error error", "logger.OrderFailed(left);")]
    public Task DoesNotReportWhenALoggerMessageMethodIsCalled(string parameters, string call) =>
        VerifyNoDiagnosticAsync(Usings + @"
public static partial class Log
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = ""Order failed: {Error}"")]
    public static partial void OrderFailed(" + parameters + @");

    public static partial void OrderFailed(" + parameters + @") { }
}

public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILogger logger)
        => result.Match(
            Left: left =>
            {
                " + call + @"
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    [Fact]
    public Task DoesNotReportWhenAnInstanceLoggerMessageMethodIsCalled() =>
        VerifyNoDiagnosticAsync(Usings + @"
public partial class Sample
{
    private readonly ILogger _logger;

    public Sample(ILogger logger) => _logger = logger;

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = ""Order failed: {Error}"")]
    private partial void OrderFailed(Error error);

    private partial void OrderFailed(Error error) => _logger.Log(LogLevel.Warning, ""Order failed: {Error}"", error);

    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left =>
            {
                OrderFailed(left);
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // The attribute decides, not the method's shape: the same helper without it is any other call.
    [Fact]
    public Task ReportsWhenTheHelperHasNoLoggerMessageAttribute() =>
        VerifyDiagnosticAsync(Usings + @"
public static class Log
{
    public static void OrderFailed(ILogger logger, Error error) { }
}

public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILogger logger)
        => result.Match(
            Left: left =>
            {
                Log.OrderFailed(logger, left);
                return [|Prelude.Left<Error, int>(left)|];
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // Run-2 functional report (under BS2-FN-007): a Left behind "!" or on either side of "??" is a value the
    // lambda can return, like a branch of ?: or switch.
    [Theory]
    [InlineData("left => [|Prelude.Left<Error, int>(left)|]!")]
    [InlineData("left => fallback ?? [|Prelude.Left<Error, int>(left)|]")]
    [InlineData("left => (fallback ?? ([|Prelude.Left<Error, int>(left)|]))!")]
    [InlineData("left => { return fallback ?? [|Prelude.Left<Error, int>(left)|]; }")]
    public Task ReportsLeftBehindNullForgivingOrCoalesce(string handler) =>
        VerifyDiagnosticAsync(Usings + @"
#nullable enable
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, Either<Error, int>? fallback)
        => result.Match(
            Left: " + handler + @",
            Right: value => Prelude.Right<Error, int>(value));
}");

    // With "!" the Left is still everything the lambda returns, so the fix applies.
    [Fact]
    public Task CodeFixLogsBeforeLeftBehindNullForgiving() =>
        VerifyCodeFixAsync(
            Usings + @"
#nullable enable
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILogger logger)
        => result.Match(
            Left: left => [|Prelude.Left<Error, int>(left)|]!,
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + @"
#nullable enable
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, ILogger logger)
        => result.Match(
            Left: left =>
            {
                logger.LogWarning(""Returning Left: {Left}"", left);
                return Prelude.Left<Error, int>(left)!;
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // On the right of "??" the Left is returned only when the left side is null: one branch, so no fix.
    [Fact]
    public Task NoCodeFixWhenLeftIsOneSideOfCoalesce() =>
        VerifyNoFixAsync(Usings + @"
#nullable enable
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, Either<Error, int>? fallback, ILogger logger)
        => result.Match(
            Left: left => fallback ?? [|Prelude.Left<Error, int>(left)|],
            Right: value => Prelude.Right<Error, int>(value));
}");

    // ---- Break-squad run 3, PR G ----

    // BS3-RS-003 (owner call D10): a directive directly behind an expression lambda. An inactive block there
    // continues the lambda's expression; once the lambda is a block, the member access has nothing to apply to.
    [Theory]
    [InlineData("#if TAGGED\n                .MapLeft(l => l)\n#endif")]
    [InlineData("#pragma warning disable CS0168")]
    public Task NoCodeFixWhenADirectiveFollowsAnExpressionLambda(string directive) =>
        VerifyNoFixAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
    {
        return result.Match(
            Left: e => [|Prelude.Left<Error, int>(e)|]
" + directive + @"
            ,
            Right: value => Prelude.Right<Error, int>(value));
    }
}");

    // A block lambda isn't rebuilt: the fix adds one line inside it, so what follows the lambda doesn't matter.
    [Fact]
    public Task CodeFixWhenADirectiveFollowsABlockLambda() =>
        VerifyCodeFixAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
    {
        return result.Match(
            Left: e =>
            {
                return [|Prelude.Left<Error, int>(e)|];
            }
#pragma warning disable CS0168
            ,
            Right: value => Prelude.Right<Error, int>(value));
    }
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result)
    {
        return result.Match(
            Left: e =>
            {
                _logger.LogWarning(""Returning Left: {Left}"", e);
                return Prelude.Left<Error, int>(e);
            }
#pragma warning disable CS0168
            ,
            Right: value => Prelude.Right<Error, int>(value));
    }
}");

    // BS3-RS-002: indent_size is the user's text. A value no project uses must not become a string of that
    // length (int.MaxValue threw OutOfMemoryException in the provider); the document's own step is used instead.
    [Theory]
    [InlineData("2147483647")]
    [InlineData("65")]
    public Task CodeFixIgnoresAnIndentSizeNoProjectUses(string indentSize) =>
        VerifyCodeFixWithConfigAsync(
            Usings + TwoSpaceSource,
            Usings + TwoSpaceFixed(@"
      {
        _log.LogWarning(""Returning Left: {Left}"", e);
        return Prelude.Left<Error, int>(e);
      }"),
            ("indent_size", indentSize));

    // ---- Break-squad run 3, PR H: fix quality ----

    // BS3-FX-006 (owner call D12): dotnet format starts Fix All from the first diagnostic it finds. When that one
    // has no fix (here: the Left is one branch of ?:) it asks without a key, and the batch fixer then finds
    // nothing to fix in the whole solution. This fix has one kind, so a request without a key means that kind.
    [Fact]
    public async Task FixAllWithoutAKeyFixesWhatHasAFix()
    {
        static string Source(string handler) => Usings + Program + @"
    public Either<Error, int> Pick(Either<Error, int> result, bool flag) =>
        result.Match(
            Left: e => flag ? Prelude.Left<Error, int>(e) : Prelude.Right<Error, int>(0),
            Right: value => Prelude.Right<Error, int>(value));

    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: e =>" + handler + @",
            Right: value => Prelude.Right<Error, int>(value));
}";

        var changed = await FixAllVerifier<MatchWithoutLoggingAnalyzer, MatchWithoutLoggingCodeFixProvider>
            .FixAllWithoutKeyAsync(Source(" Prelude.Left<Error, int>(e)")).ConfigureAwait(true);

        Assert.Equal(
            Source(@"
            {
                _logger.LogWarning(""Returning Left: {Left}"", e);
                return Prelude.Left<Error, int>(e);
            }"),
            changed);
    }

    // BS3-FX-007: the inserted call has to be one the rule counts. When "LogWarning" on the logger is the
    // project's own method, the fixed code is still reported, and every further run adds another line.
    [Theory]
    [InlineData(@"
    public static class AppLogging
    {
        public static void LogWarning(this Microsoft.Extensions.Logging.ILogger logger, string message, params object[] args) { }
    }

    public class Service
    {
        private readonly Microsoft.Extensions.Logging.ILogger _logger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
")]
    [InlineData(@"
    public abstract class OwnLogger : Microsoft.Extensions.Logging.ILogger
    {
        public abstract System.IDisposable BeginScope<TState>(TState state);
        public abstract bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel);
        public abstract void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, System.Exception exception, System.Func<TState, System.Exception, string> formatter);
        public void LogWarning(string message, params object[] args) { }
    }

    public class Service
    {
        private readonly OwnLogger _logger;

        public Service(OwnLogger logger) => _logger = logger;
")]
    public Task NoCodeFixWhenLogWarningIsTheProjectsOwnMethod(string declarations) =>
        VerifyNoFixAsync(@"using LanguageExt;
using LanguageExt.Common;

namespace App
{" + declarations + @"
        public Either<Error, int> Handle(Either<Error, int> result) =>
            result.Match(
                Left: e => [|Prelude.Left<Error, int>(e)|],
                Right: value => Prelude.Right<Error, int>(value));
    }
}");

    // BS3-RS-004: applied the way a host applies it, the added using is one new line. A directive made with
    // default tokens let the host write its own line ending and re-indent the lines after it.
    [Fact]
    public Task AppliedFixAddsTheUsingAndLeavesTheNextLinesAlone() =>
        FixAllVerifier<MatchWithoutLoggingAnalyzer, MatchWithoutLoggingCodeFixProvider>.VerifyAppliedFixAsync(
            Crlf(@"namespace App
{
  using LanguageExt;
  using LanguageExt.Common;

  /// <summary>Probe.</summary>
  public class Sample
  {
    private readonly Microsoft.Extensions.Logging.ILogger _logger;

    public Sample(Microsoft.Extensions.Logging.ILogger logger) => _logger = logger;

    public Either<Error, int> Handle(Either<Error, int> result) =>
      result.Match(
        Left: e =>
        {
          return Prelude.Left<Error, int>(e);
        },
        Right: value => Prelude.Right<Error, int>(value));
  }
}"),
            Crlf(@"namespace App
{
  using LanguageExt;
  using LanguageExt.Common;
  using Microsoft.Extensions.Logging;

  /// <summary>Probe.</summary>
  public class Sample
  {
    private readonly Microsoft.Extensions.Logging.ILogger _logger;

    public Sample(Microsoft.Extensions.Logging.ILogger logger) => _logger = logger;

    public Either<Error, int> Handle(Either<Error, int> result) =>
      result.Match(
        Left: e =>
        {
          _logger.LogWarning(""Returning Left: {Left}"", e);
          return Prelude.Left<Error, int>(e);
        },
        Right: value => Prelude.Right<Error, int>(value));
  }
}"));

    // BS3-RS-006: /** */ is a comment too (documentation-comment trivia when the parser reads doc comments).
    [Fact]
    public Task CodeFixKeepsDocStyleCommentInFrontOfAnExpressionBody() =>
        VerifyCodeFixAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: e => /** the caller retries on Left */ [|Prelude.Left<Error, int>(e)|],
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: e =>
            {
                _logger.LogWarning(""Returning Left: {Left}"", e);
                /** the caller retries on Left */
                return Prelude.Left<Error, int>(e);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // BS3-RS-007: in a file with no usings, #define has to stay first (CS1032), and extern alias comes before
    // every using. The new using goes behind them, and the file header stays on top.
    [Theory]
    [InlineData("#define AUDIT\n", "#define AUDIT\nusing Microsoft.Extensions.Logging;\n\n")]
    [InlineData("// Copyright (c) Probe.\n#define AUDIT\n#undef AUDIT\n\n", "// Copyright (c) Probe.\n#define AUDIT\n#undef AUDIT\n\nusing Microsoft.Extensions.Logging;\n\n")]
    public Task CodeFixAddsUsingBehindDefineDirectives(string top, string fixedTop) =>
        VerifyCodeFixAsync(top + NoUsingsMembers, fixedTop + NoUsingsMembersFixed);

    // BS3-CF-006: the header stays above extern alias, and the using goes behind it. (CS0430: the test
    // compilation has no reference with that alias; the fix only has to add no error of its own.)
    [Fact]
    public Task CodeFixAddsUsingBehindExternAlias() =>
        AnalyzerVerifier<MatchWithoutLoggingAnalyzer, MatchWithoutLoggingCodeFixProvider>.VerifyCodeFixAsync(
            "// Copyright (c) Probe.\nextern alias Self;\n\n" + NoUsingsMembers,
            "// Copyright (c) Probe.\nextern alias Self;\nusing Microsoft.Extensions.Logging;\n\n" + NoUsingsMembersFixed,
            allowedCompilerDiagnostics: "CS0430");

    // BS3-CF-003: where the file's usings are sorted, the new one goes to its place among them (System first
    // unless dotnet_sort_system_directives_first says otherwise), so an import-order check stays clean.
    private const string SortedUsingsMembers = @"
namespace Zeta
{
    public class Marker { }
}

public class Sample
{
    private readonly Microsoft.Extensions.Logging.ILogger _logger;

    public Sample(Microsoft.Extensions.Logging.ILogger logger) => _logger = logger;

    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: e =>
            {
                return [|Prelude.Left<Error, int>(e)|];
            },
            Right: value => Prelude.Right<Error, int>(value));
}";

    private static readonly string SortedUsingsMembersFixed = SortedUsingsMembers
        .Replace("                return [|Prelude", "                _logger.LogWarning(\"Returning Left: {Left}\", e);\n                return [|Prelude", StringComparison.Ordinal)
        .Replace("[|", string.Empty, StringComparison.Ordinal)
        .Replace("|]", string.Empty, StringComparison.Ordinal);

    [Fact]
    public Task CodeFixAddsUsingAtItsSortedPlace() =>
        VerifyCodeFixAsync(
            "using System;\nusing LanguageExt;\nusing LanguageExt.Common;\nusing Zeta;\n" + SortedUsingsMembers,
            "using System;\nusing LanguageExt;\nusing LanguageExt.Common;\nusing Microsoft.Extensions.Logging;\nusing Zeta;\n" + SortedUsingsMembersFixed);

    [Fact]
    public Task CodeFixAddsUsingAtItsSortedPlaceWithoutSystemFirst() =>
        VerifyCodeFixWithConfigAsync(
            "using LanguageExt;\nusing LanguageExt.Common;\nusing System;\nusing Zeta;\n" + SortedUsingsMembers,
            "using LanguageExt;\nusing LanguageExt.Common;\nusing Microsoft.Extensions.Logging;\nusing System;\nusing Zeta;\n" + SortedUsingsMembersFixed,
            ("dotnet_sort_system_directives_first", "false"));

    // The sorted place must not be inside an #if group: here it would be in front of "#endif".
    [Fact]
    public Task CodeFixAddsUsingAtTheEndWhenItsSortedPlaceIsInsideAConditionalGroup() =>
        VerifyCodeFixAsync(
            "#define EXTRA\nusing LanguageExt;\nusing LanguageExt.Common;\n#if EXTRA\nusing static System.Math;\n#endif\nusing Zeta;\n" + SortedUsingsMembers,
            "#define EXTRA\nusing LanguageExt;\nusing LanguageExt.Common;\n#if EXTRA\nusing static System.Math;\n#endif\nusing Zeta;\nusing Microsoft.Extensions.Logging;\n" + SortedUsingsMembersFixed);

    // Usings that aren't sorted get the new one at the end, as before.
    [Fact]
    public Task CodeFixAddsUsingAtTheEndWhenTheUsingsAreNotSorted() =>
        VerifyCodeFixAsync(
            "using Zeta;\nusing LanguageExt;\nusing LanguageExt.Common;\n" + SortedUsingsMembers,
            "using Zeta;\nusing LanguageExt;\nusing LanguageExt.Common;\nusing Microsoft.Extensions.Logging;\n" + SortedUsingsMembersFixed);

    // BS3-CF-004: with indent_style = tab, one level is indent_size columns, written with a tab for every
    // tab_width columns and spaces for the rest. Here a level is 4 columns and a tab is 8.
    [Fact]
    public Task CodeFixIndentsWithTabsOfAnotherWidthThanTheIndentSize() =>
        VerifyCodeFixWithConfigAsync(
            Usings + @"
public class Sample
{
    private readonly ILogger _logger;

    public Sample(ILogger logger) => _logger = logger;

    public Either<Error, int> Handle(Either<Error, int> result) =>
	result.Match(
	    Left: e => [|Prelude.Left<Error, int>(e)|],
	    Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + @"
public class Sample
{
    private readonly ILogger _logger;

    public Sample(ILogger logger) => _logger = logger;

    public Either<Error, int> Handle(Either<Error, int> result) =>
	result.Match(
	    Left: e =>
	    {
		_logger.LogWarning(""Returning Left: {Left}"", e);
		return Prelude.Left<Error, int>(e);
	    },
	    Right: value => Prelude.Right<Error, int>(value));
}",
            ("indent_style", "tab"),
            ("indent_size", "4"),
            ("tab_width", "8"));

    // BS3-CF-005: without indent_size, the step comes from the lines that open a block. Continuation lines
    // indented twice as far (here) said 8, and the block came out eight columns in.
    [Fact]
    public Task CodeFixTakesTheIndentStepFromBlocksNotFromContinuationLines() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    private readonly ILogger _logger;
    public Sample(ILogger logger) => _logger = logger;
    public Either<Error, int> Handle(Either<Error, int> result) =>
            result.Match(
                    Left: e => [|Prelude.Left<Error, int>(e)|],
                    Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + @"
public class Sample
{
    private readonly ILogger _logger;
    public Sample(ILogger logger) => _logger = logger;
    public Either<Error, int> Handle(Either<Error, int> result) =>
            result.Match(
                    Left: e =>
                    {
                        _logger.LogWarning(""Returning Left: {Left}"", e);
                        return Prelude.Left<Error, int>(e);
                    },
                    Right: value => Prelude.Right<Error, int>(value));
}");

    // #18 review: a line inside a string literal that ends with "{" opens no block. JSON in a raw string, indented
    // by two, outnumbers this file's own blocks, and the step came out as 2.
    [Fact]
    public Task CodeFixTakesTheIndentStepFromBlocksNotFromBracesInsideAString() =>
        VerifyCodeFixAsync(
            Usings + @"
public class Sample
{
    private readonly ILogger _logger;
    public Sample(ILogger logger) => _logger = logger;
    public const string Payload = """"""
        {
          ""order"": {
            ""lines"": {
              ""first"": {
                ""id"": 1
              }
            }
          }
        }
        """""";
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: e => [|Prelude.Left<Error, int>(e)|],
            Right: value => Prelude.Right<Error, int>(value));
}",
            Usings + @"
public class Sample
{
    private readonly ILogger _logger;
    public Sample(ILogger logger) => _logger = logger;
    public const string Payload = """"""
        {
          ""order"": {
            ""lines"": {
              ""first"": {
                ""id"": 1
              }
            }
          }
        }
        """""";
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: e =>
            {
                _logger.LogWarning(""Returning Left: {Left}"", e);
                return Prelude.Left<Error, int>(e);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // #18 review round 2: an extern alias inside an #if group. Behind it, the using would sit inside the group
    // and be missing in the other configuration; with the group switched off, the using would stand in front of
    // an extern alias there (CS0439). There is no place that is right in every configuration, so no fix.
    [Theory]
    [InlineData("#define LEGACY\n#if LEGACY\nextern alias Self;\n#endif\n\n")]
    [InlineData("#if LEGACY\nextern alias Self;\n#endif\n\n")]
    // #18 review round 3: the same for a #define in a group that is switched off (CS1032 where it is on).
    [InlineData("#if LEGACY\n#define VERBOSE\n#endif\n\n")]
    [InlineData("#if LEGACY\n  # undef VERBOSE\n#endif\n\n")]
    // #18 review round 4: a second alias in a switched-off group, behind one that is always there.
    [InlineData("extern alias Self;\n#if LEGACY\nextern alias Other;\n#endif\n\n")]
    public Task NoCodeFixWhenTheUsingWouldMeetAConditionalExternAlias(string top) =>
        AnalyzerVerifier<MatchWithoutLoggingAnalyzer, MatchWithoutLoggingCodeFixProvider>.VerifyNoFixAsync(
            top + NoUsingsMembers,
            null,
            "CS0430");

    // #18 review round 2: with dotnet_separate_import_directive_groups = true, usings whose first name part
    // differs are separated by a blank line, and the new using has to keep that layout.
    private static Task VerifyUsingGroupsAsync(string usings, string fixedUsings, string zetaNamespace = "Zeta") =>
        VerifyCodeFixWithConfigAsync(
            usings + SortedUsingsMembers.Replace("namespace Zeta", "namespace " + zetaNamespace, StringComparison.Ordinal),
            fixedUsings + SortedUsingsMembersFixed.Replace("namespace Zeta", "namespace " + zetaNamespace, StringComparison.Ordinal),
            ("dotnet_separate_import_directive_groups", "true"));

    [Fact]
    public Task CodeFixAddsUsingAsItsOwnGroupBetweenGroups() =>
        VerifyUsingGroupsAsync(
            "using System;\n\nusing LanguageExt;\nusing LanguageExt.Common;\n\nusing Zeta;\n",
            "using System;\n\nusing LanguageExt;\nusing LanguageExt.Common;\n\nusing Microsoft.Extensions.Logging;\n\nusing Zeta;\n");

    [Fact]
    public Task CodeFixAddsUsingToTheGroupItBelongsTo() =>
        VerifyUsingGroupsAsync(
            "using System;\n\nusing LanguageExt;\nusing LanguageExt.Common;\n\nusing Microsoft.Zeta;\n",
            "using System;\n\nusing LanguageExt;\nusing LanguageExt.Common;\n\nusing Microsoft.Extensions.Logging;\nusing Microsoft.Zeta;\n",
            "Microsoft.Zeta");

    [Fact]
    public Task CodeFixAddsUsingAsItsOwnGroupAtTheEnd() =>
        VerifyUsingGroupsAsync(
            "using System;\n\nusing LanguageExt;\nusing LanguageExt.Common;\n",
            "using System;\n\nusing LanguageExt;\nusing LanguageExt.Common;\n\nusing Microsoft.Extensions.Logging;\n");

    // Without the option, a blank line between usings is left where it is and the new one follows the one before it.
    [Fact]
    public Task CodeFixAddsUsingBehindThePreviousOneWhenGroupsAreNotAsked() =>
        VerifyCodeFixAsync(
            "using System;\n\nusing LanguageExt;\nusing LanguageExt.Common;\n\nusing Zeta;\n" + SortedUsingsMembers,
            "using System;\n\nusing LanguageExt;\nusing LanguageExt.Common;\nusing Microsoft.Extensions.Logging;\n\nusing Zeta;\n" + SortedUsingsMembersFixed);

    // ---- Break-squad run 3, PR I: rule accuracy ----

    // BS3-FN-002 (owner call D8.1): a comment counts for the innermost handler it sits in. One written for the
    // handler of a nested Match says nothing about the handler around it.
    [Theory]
    [InlineData(@"var inner = other.Match(
                    // TFP002: PaymentService logs this inner failure.
                    Left: e => Prelude.Left<Error, int>(e),
                    Right: value => Prelude.Right<Error, int>(value));")]
    [InlineData(@"var inner = other.Match(
                    Left: e =>
                    {
                        // TFP002: PaymentService logs this inner failure.
                        return Prelude.Left<Error, int>(e);
                    },
                    Right: value => Prelude.Right<Error, int>(value));")]
    public Task ReportsOuterHandlerWhenTheCommentBelongsToANestedHandler(string nested) =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, Either<Error, int> other)
        => result.Match(
            Left: outer =>
            {
                " + nested + @"
                return [|Prelude.Left<Error, int>(outer)|];
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // The outer handler's own comment still counts for it, and not for the handler nested in it.
    [Fact]
    public Task ReportsNestedHandlerWhenTheCommentBelongsToTheOuterHandler() =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, Either<Error, int> other)
        => result.Match(
            Left: outer =>
            {
                // TFP002: the caller logs the outer failure.
                var inner = other.Match(
                    Left: e => [|Prelude.Left<Error, int>(e)|],
                    Right: value => Prelude.Right<Error, int>(value));
                return Prelude.Left<Error, int>(outer);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // A log call is different: one that runs inside the handler counts for it, also from a nested handler.
    [Fact]
    public Task DoesNotReportOuterHandlerWhenANestedHandlerLogs() =>
        VerifyNoDiagnosticAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, Either<Error, int> other, ILogger logger)
        => result.Match(
            Left: outer =>
            {
                var inner = other.Match(
                    Left: e =>
                    {
                        logger.LogWarning(""inner failed: {Error}"", e);
                        return Prelude.Left<Error, int>(e);
                    },
                    Right: value => Prelude.Right<Error, int>(value));
                return Prelude.Left<Error, int>(outer);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // BS3-FN-005 (owner call D8.2): the value of an assignment is what was assigned, so a Left returned through
    // "=" or "??=" is returned like one behind "??".
    [Theory]
    [InlineData("left => last = [|Prelude.Left<Error, int>(left)|]")]
    [InlineData("left => (last = [|Prelude.Left<Error, int>(left)|])")]
    [InlineData("left => { return last = [|Prelude.Left<Error, int>(left)|]; }")]
    [InlineData("left => cached ??= [|Prelude.Left<Error, int>(left)|]")]
    public Task ReportsLeftReturnedThroughAnAssignment(string handler) =>
        VerifyDiagnosticAsync(Usings + @"
#nullable enable
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, Either<Error, int> last, Either<Error, int>? cached)
        => result.Match(
            Left: " + handler + @",
            Right: value => Prelude.Right<Error, int>(value));
}");

    // The Left is the right-hand side of something, not the whole returned value, so there is no fix (as for ??).
    [Theory]
    [InlineData("left => last = [|Prelude.Left<Error, int>(left)|]")]
    [InlineData("left => cached ??= [|Prelude.Left<Error, int>(left)|]")]
    public Task NoCodeFixWhenLeftIsReturnedThroughAnAssignment(string handler) =>
        VerifyNoFixAsync(Usings + @"
#nullable enable
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, Either<Error, int> last, Either<Error, int>? cached, ILogger logger)
        => result.Match(
            Left: " + handler + @",
            Right: value => Prelude.Right<Error, int>(value));
}");

    // BS3-FN-006: "///" is a comment where the parser doesn't read doc comments and documentation trivia where
    // it does (GenerateDocumentationFile). The same source has to give the same answer in both.
    [Fact]
    public Task DoesNotReportWhenAcknowledgedWithThreeSlashes() =>
        VerifyNoDiagnosticAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Right: value => Prelude.Right<Error, int>(value),
            /// TFP002: logged by the caller.
            Left: e => Prelude.Left<Error, int>(e));
}");

#if LANGUAGEEXT_V4
    // BS3-FN-004 (owner call D8.3): LanguageExt v4's other spellings of the same call. v5 has none of them for Either.
    [Theory]
    [InlineData("Prelude.match(result, Right: value => Prelude.Right<Error, int>(value), Left: e => [|Prelude.Left<Error, int>(e)|])")]
    [InlineData("result.MatchUnsafe(Right: value => Prelude.Right<Error, int>(value), Left: e => [|Prelude.Left<Error, int>(e)|])")]
    [InlineData("Prelude.matchUnsafe(maybe, Some: value => Prelude.Right<Error, int>(value), None: () => [|Prelude.Left<Error, int>(Error.New(\"none\"))|])")]
    public Task ReportsTheOtherSpellingsOfMatch(string call) =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result, Option<int> maybe) => " + call + @";
}");

    [Theory]
    [InlineData("Prelude.match(result, Right: value => Prelude.Right<Error, int>(value), Left: e =>", ")")]
    [InlineData("result.MatchUnsafe(Right: value => Prelude.Right<Error, int>(value), Left: e =>", ")")]
    public Task CodeFixLogsInTheOtherSpellingsOfMatch(string start, string end) =>
        VerifyCodeFixAsync(
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        " + start + " [|Prelude.Left<Error, int>(e)|]" + end + @";
}",
            Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        " + start + @"
        {
            _logger.LogWarning(""Returning Left: {Left}"", e);
            return Prelude.Left<Error, int>(e);
        }" + end + @";
}");
#endif

    // BS3-UX-001 (owner call D13): the comment has to stand on its own line directly in front of the argument.
    // These placements are reported, and TFP002.md names them.
    [Theory]
    [InlineData(@"
        // TFP002: logged by the caller.
        return result.Match(Left: e => [|Prelude.Left<Error, int>(e)|], Right: value => Prelude.Right<Error, int>(value));")]
    [InlineData(@"
        return result.Match(
            // TFP002: logged by the caller.
            Right: value => Prelude.Right<Error, int>(value), Left: e => [|Prelude.Left<Error, int>(e)|]);")]
    [InlineData(@"
        return result.Match(Right: value => Prelude.Right<Error, int>(value), Left: // TFP002: logged by the caller.
            e => [|Prelude.Left<Error, int>(e)|]);")]
    public Task ReportsWhenTheCommentIsNotDirectlyInFrontOfTheArgument(string body) =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result)
    {" + body + @"
    }
}");

    // #19 review: Match has overloads that take Action handlers. A handler bound to one returns nothing, so it
    // returns no Left: "e => State = Left(e)" stores the failure, and that is not what this rule is about.
    [Theory]
    [InlineData("e => State = Prelude.Left<Error, int>(e)")]
    [InlineData("e => { State = Prelude.Left<Error, int>(e); }")]
    [InlineData("e => Prelude.Left<Error, int>(e)")]
    public Task DoesNotReportAHandlerThatReturnsNothing(string handler) =>
        VerifyNoDiagnosticAsync(Usings + @"
public class Sample
{
    public Either<Error, int> State { get; set; }

    public int Value { get; set; }

    public void Handle(Either<Error, int> result)
    {
        result.Match(
            Right: value => { Value = value; },
            Left: " + handler + @");
    }
}");

    // Prelude.match for Option exists in LanguageExt v4 and v5, so this spelling is checked on both.
    [Fact]
    public Task ReportsPreludeMatchOnOption() =>
        VerifyDiagnosticAsync(Usings + @"
public class Sample
{
    public Either<Error, int> Handle(Option<int> maybe) =>
        Prelude.match(maybe, Some: value => Prelude.Right<Error, int>(value), None: () => [|Prelude.Left<Error, int>(Error.New(""none""))|]);
}");
}
