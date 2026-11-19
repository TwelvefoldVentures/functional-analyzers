using Twelvefold.FunctionalAnalyzers.Analyzers;
using Twelvefold.FunctionalAnalyzers.CodeFixes;
using Twelvefold.FunctionalAnalyzers.Tests.Verifiers;
using Xunit;

namespace Twelvefold.FunctionalAnalyzers.Tests.Analyzers;

public partial class MatchWithoutLoggingAnalyzerTests
{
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

    // Without the option, a blank line between usings is left where it is and the new one follows the one before it.
    [Fact]
    public Task CodeFixAddsUsingBehindThePreviousOneWhenGroupsAreNotAsked() =>
        VerifyCodeFixAsync(
            "using System;\n\nusing LanguageExt;\nusing LanguageExt.Common;\n\nusing Zeta;\n" + SortedUsingsMembers,
            "using System;\n\nusing LanguageExt;\nusing LanguageExt.Common;\nusing Microsoft.Extensions.Logging;\n\nusing Zeta;\n" + SortedUsingsMembersFixed);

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

    [Fact]
    public Task CodeFixLogsBeforeANestedReturn() =>
        VerifyCodeFixAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                if (left.Code > 0)
                {
                    return [|Prelude.Left<Error, int>(left)|];
                }

                return Prelude.Right<Error, int>(0);
            },
            Right: value => Prelude.Right<Error, int>(value));
}", Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                if (left.Code > 0)
                {
                    _logger.LogWarning(""Returning Left: {Left}"", left);
                    return Prelude.Left<Error, int>(left);
                }

                return Prelude.Right<Error, int>(0);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // "if (c) return Left(e);" has no block to put a second statement in. The fix doesn't build one.
    [Fact]
    public Task NoCodeFixForAReturnThatIsNotInABlock() =>
        VerifyNoFixAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                if (left.Code > 0) return [|Prelude.Left<Error, int>(left)|];
                return Prelude.Right<Error, int>(0);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // Fix All over two handlers that both need the using adds it once.
    [Fact]
    public Task FixAllAddsTheUsingOnce() =>
        FixAllVerifier<MatchWithoutLoggingAnalyzer, MatchWithoutLoggingCodeFixProvider>.VerifyFixAllAsync(@"using LanguageExt;
using LanguageExt.Common;

public class C
{
    private readonly Microsoft.Extensions.Logging.ILogger _log = null!;

    public Either<Error, int> A(Either<Error, int> r) =>
        r.Match(Left: e => Prelude.Left<Error, int>(e), Right: v => Prelude.Right<Error, int>(v));

    public Either<Error, int> B(Either<Error, int> r) =>
        r.Match(Left: e => Prelude.Left<Error, int>(e), Right: v => Prelude.Right<Error, int>(v));
}
",
            "Log with '_log' before returning Left",
            @"using LanguageExt;
using LanguageExt.Common;
using Microsoft.Extensions.Logging;

public class C
{
    private readonly Microsoft.Extensions.Logging.ILogger _log = null!;

    public Either<Error, int> A(Either<Error, int> r) =>
        r.Match(Left: e =>
        {
            _log.LogWarning(""Returning Left: {Left}"", e);
            return Prelude.Left<Error, int>(e);
        }, Right: v => Prelude.Right<Error, int>(v));

    public Either<Error, int> B(Either<Error, int> r) =>
        r.Match(Left: e =>
        {
            _log.LogWarning(""Returning Left: {Left}"", e);
            return Prelude.Left<Error, int>(e);
        }, Right: v => Prelude.Right<Error, int>(v));
}
");

    // Any log call silences the rule for the whole handler, so a fix that logged only the reported return would
    // leave the handler's other Left unlogged and unreported. The fix logs before every Left the handler returns.
    [Fact]
    public Task CodeFixLogsBeforeEveryLeftTheHandlerReturns() =>
        VerifyCodeFixAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                if (left.Code > 0)
                {
                    return [|Prelude.Left<Error, int>(left)|];
                }

                return Prelude.Left<Error, int>(Error.New(""wrapped""));
            },
            Right: value => Prelude.Right<Error, int>(value));
}", Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                if (left.Code > 0)
                {
                    _logger.LogWarning(""Returning Left: {Left}"", left);
                    return Prelude.Left<Error, int>(left);
                }

                _logger.LogWarning(""Returning Left: {Left}"", left);
                return Prelude.Left<Error, int>(Error.New(""wrapped""));
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // When one of the handler's Lefts can't get a log line (a branch of ?:, a return outside a block), logging the
    // others would silence the rule with that path still unlogged. No fix.
    [Theory]
    [InlineData("if (left.Code > 1) return Prelude.Left<Error, int>(left);")]
    [InlineData("if (left.Code > 1) { return left.Code > 2 ? Prelude.Left<Error, int>(left) : Prelude.Right<Error, int>(2); }")]
    public Task NoCodeFixWhenAnotherLeftOfTheHandlerCannotBeLogged(string otherReturn) =>
        VerifyNoFixAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                if (left.Code > 0)
                {
                    return [|Prelude.Left<Error, int>(left)|];
                }

                " + otherReturn + @"
                return Prelude.Right<Error, int>(0);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // PR #21 review: the fix writes a log line before every Left, so the logger has to be non-null at each of them,
    // not only at the reported one. Here it is checked before the first return and may be null at the second.
    [Fact]
    public Task NoCodeFixWhenTheLoggerMayBeNullAtAnotherLeft() =>
        VerifyNoFixAsync(Usings + @"
#nullable enable
public class Sample
{
    private readonly ILogger? _logger;

    public Sample(ILogger? logger = null) => _logger = logger;

    public Either<Error, int> Handle(Either<Error, int> result)
        => result.Match(
            Left: left =>
            {
                if (_logger is not null)
                {
                    return [|Prelude.Left<Error, int>(left)|];
                }

                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // PR #21 re-review: a return in a switch section gets its log line inside the section, on the case label's
    // line when the return shares it.
    [Fact]
    public Task CodeFixLogsBeforeAReturnInASwitchSection() =>
        VerifyCodeFixAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                switch (left.Code)
                {
                    case 1:
                        return [|Prelude.Left<Error, int>(left)|];
                    default:
                        return Prelude.Right<Error, int>(0);
                }
            },
            Right: value => Prelude.Right<Error, int>(value));
}", Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                switch (left.Code)
                {
                    case 1:
                        _logger.LogWarning(""Returning Left: {Left}"", left);
                        return Prelude.Left<Error, int>(left);
                    default:
                        return Prelude.Right<Error, int>(0);
                }
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    [Fact]
    public Task CodeFixLogsBeforeAReturnOnTheCaseLabelLine() =>
        VerifyCodeFixAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                switch (left.Code)
                {
                    case 1: return [|Prelude.Left<Error, int>(left)|];
                    default: return Prelude.Right<Error, int>(0);
                }
            },
            Right: value => Prelude.Right<Error, int>(value));
}", Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                switch (left.Code)
                {
                    case 1: _logger.LogWarning(""Returning Left: {Left}"", left); return Prelude.Left<Error, int>(left);
                    default: return Prelude.Right<Error, int>(0);
                }
            },
            Right: value => Prelude.Right<Error, int>(value));
}");
}
