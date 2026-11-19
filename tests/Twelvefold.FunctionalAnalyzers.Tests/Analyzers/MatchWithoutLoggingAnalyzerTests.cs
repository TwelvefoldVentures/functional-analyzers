using System.Diagnostics.CodeAnalysis;
using Twelvefold.FunctionalAnalyzers.Analyzers;
using Twelvefold.FunctionalAnalyzers.CodeFixes;
using Twelvefold.FunctionalAnalyzers.Helpers;
using Twelvefold.FunctionalAnalyzers.Tests.Verifiers;
using Xunit;

namespace Twelvefold.FunctionalAnalyzers.Tests.Analyzers;

[SuppressMessage("Usage", "CA1515:Consider making public types internal", Justification = "xUnit requires public test classes for discovery.")]
[Trait("Category", "Unit")]
public partial class MatchWithoutLoggingAnalyzerTests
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

    private const string Program = @"
public class Sample
{
    public static int Count;
    private readonly ILogger _logger;

    public Sample(ILogger logger) => _logger = logger;
";

    [Fact]
    public void MessageDoesNotAssumeLeftBranch() =>
        Assert.Equal(
            "Log before returning Left from Match",
            DiagnosticDescriptors.MatchWithoutLogging.MessageFormat.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private const string KeywordLogger = @"
public class Sample
{
    private readonly ILogger @event;

    public Sample(ILogger logger) => @event = logger;
";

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

    private static string Crlf(string source) => source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);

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

    // ---- Review 2026-11-19: returns anywhere in the handler, logging that runs, the comment's own word ----

    // A Left returned from inside an if, a switch section or a try is returned by the handler as surely as one at
    // the top of its block.
    [Theory]
    [InlineData("if (left.Code > 0) { return [|Prelude.Left<Error, int>(left)|]; }")]
    [InlineData("if (left.Code > 0) return [|Prelude.Left<Error, int>(left)|];")]
    [InlineData("switch (left.Code) { case 1: return [|Prelude.Left<Error, int>(left)|]; }")]
    [InlineData("try { if (left.Code > 0) { return [|Prelude.Left<Error, int>(left)|]; } } finally { Count++; }")]
    [InlineData("foreach (var _ in new[] { 1 }) { return [|Prelude.Left<Error, int>(left)|]; }")]
    public Task ReportsLeftReturnedFromANestedStatement(string statement) =>
        VerifyDiagnosticAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                " + statement + @"
                return Prelude.Right<Error, int>(0);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // A return inside a lambda or local function in the handler returns from that function, not the handler.
    [Theory]
    [InlineData("System.Func<Either<Error, int>> make = () => Prelude.Left<Error, int>(left); return make();")]
    [InlineData("Either<Error, int> Make() { return Prelude.Left<Error, int>(left); } return Make();")]
    public Task DoesNotReportLeftReturnedFromANestedFunction(string body) =>
        VerifyNoDiagnosticAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left => { " + body + @" },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // A log call in a lambda the handler only stores, or returns, doesn't run when the Left is handed on.
    [Theory]
    [InlineData("System.Action log = () => _logger.LogWarning(\"Failure\");")]
    [InlineData("System.Action log = delegate { _logger.LogWarning(\"Failure\"); };")]
    public Task ReportsWhenTheOnlyLogCallIsInAStoredLambda(string statement) =>
        VerifyDiagnosticAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                " + statement + @"
                return [|Prelude.Left<Error, int>(left)|];
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // A lambda passed to a call is the callee's to run, as a nested Match handler is; a local function runs
    // where the handler calls it. Both count.
    [Theory]
    [InlineData("Run(() => _logger.LogWarning(\"Failure\"));")]
    [InlineData("Run((System.Action)(() => _logger.LogWarning(\"Failure\")));")]
    [InlineData("void Log() => _logger.LogWarning(\"Failure\"); Log();")]
    public Task DoesNotReportWhenTheLogCallIsInALambdaPassedToACallOrALocalFunction(string statement) =>
        VerifyNoDiagnosticAsync(Usings + Program + @"
    private static void Run(System.Action action) => action();

    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                " + statement + @"
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // The comment has to start with the rule's ID: a comment that only mentions it says nothing about the handler.
    [Theory]
    [InlineData("// Not TFP002-safe yet.")]
    [InlineData("// See TFP002.md")]
    [InlineData("// TFP0021: another rule.")]
    public Task ReportsWhenACommentOnlyMentionsTheRule(string comment) =>
        VerifyDiagnosticAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                " + comment + @"
                return [|Prelude.Left<Error, int>(left)|];
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    [Theory]
    [InlineData("// TFP002")]
    [InlineData("//TFP002: the caller logs it.")]
    [InlineData("//   TFP002 - the caller logs it.")]
    [InlineData("/// TFP002: the caller logs it.")]
    public Task DoesNotReportWhenACommentStartsWithTheRule(string comment) =>
        VerifyNoDiagnosticAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                " + comment + @"
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // PR #21 review: a lambda the handler stores in a local and then calls runs with the handler; its log call counts.
    [Theory]
    [InlineData("log();")]
    [InlineData("log.Invoke();")]
    [InlineData("log?.Invoke();")]
    [InlineData("(log).Invoke();")]
    [InlineData("((System.Action)log)();")]
    [InlineData("log!();")]
    [InlineData("log!.Invoke();")]
    public Task DoesNotReportWhenTheHandlerCallsTheStoredLambdaThatLogs(string call) =>
        VerifyNoDiagnosticAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                System.Action log = () => _logger.LogWarning(""Failure"");
                " + call + @"
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // Calling another delegate, or only naming the stored one, doesn't run the log call.
    [Theory]
    [InlineData("System.Action other = () => { }; other();")]
    [InlineData("System.Action copy = log;")]
    [InlineData("_ = nameof(log);")]
    public Task ReportsWhenTheStoredLambdaThatLogsIsNotCalled(string statement) =>
        VerifyDiagnosticAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                System.Action log = () => _logger.LogWarning(""Failure"");
                " + statement + @"
                return [|Prelude.Left<Error, int>(left)|];
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // PR #21 re-review: a lambda invoked on the spot runs with the handler.
    [Theory]
    [InlineData("((System.Action)(() => _logger.LogWarning(\"Failure\")))();")]
    [InlineData("new System.Action(() => _logger.LogWarning(\"Failure\")).Invoke();")]
    public Task DoesNotReportWhenTheLoggingLambdaIsInvokedOnTheSpot(string statement) =>
        VerifyNoDiagnosticAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                " + statement + @"
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // PR #21 re-review: a call to the stored lambda counts only when that call itself runs with the handler, not
    // when it sits in another stored lambda that is never called.
    [Fact]
    public Task ReportsWhenTheStoredLambdaIsOnlyCalledFromALambdaThatNeverRuns() =>
        VerifyDiagnosticAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                System.Action log = () => _logger.LogWarning(""Failure"");
                System.Action later = () => log();
                return [|Prelude.Left<Error, int>(left)|];
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // ...and does count when that other lambda is itself called.
    [Fact]
    public Task DoesNotReportWhenTheStoredLambdaIsCalledThroughAnotherThatRuns() =>
        VerifyNoDiagnosticAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                System.Action log = () => _logger.LogWarning(""Failure"");
                System.Action later = () => log();
                later();
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // A lambda that calls itself is code that doesn't compile (CS0165), and the analyzer must still finish on it.
    [Fact]
    public async Task FinishesOnALambdaThatCallsItself()
    {
        var diagnostics = await DiagnosticRunner.GetDiagnosticsWithLanguageExtAsync(new MatchWithoutLoggingAnalyzer(), @"
using LanguageExt;
using LanguageExt.Common;
public class Sample
{
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                System.Action log = () => log();
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}").ConfigureAwait(true);

        Assert.Single(diagnostics);
    }

    // PR #21 round 3: a stored lambda that calls another stored lambda, both called, runs the log call.
    [Fact]
    public Task DoesNotReportWhenNestedStoredLambdasAreBothCalled() =>
        VerifyNoDiagnosticAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                System.Action outer = () =>
                {
                    System.Action inner = () => _logger.LogWarning(""Failure"");
                    inner();
                };
                outer();
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // PR #21 round 3: a stored lambda passed to a call counts like the same lambda passed directly.
    [Fact]
    public Task DoesNotReportWhenTheStoredLambdaIsPassedToACall() =>
        VerifyNoDiagnosticAsync(Usings + Program + @"
    private static void Run(System.Action action) => action();

    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                System.Action logIt = () => _logger.LogWarning(""Failure"");
                Run(logIt);
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");

    // PR #21 round 5: a local function counts like a stored lambda, only when the handler calls it, or passes it
    // to a call, from code that itself runs.
    [Theory]
    [InlineData("void Log() => _logger.LogWarning(\"Failure\");")]
    [InlineData("void Log() => _logger.LogWarning(\"Failure\"); System.Action later = () => Log();")]
    [InlineData("void Log() => _logger.LogWarning(\"Failure\"); void Later() => Log();")]
    [InlineData("System.Action log = () => _logger.LogWarning(\"Failure\"); void Later() => log();")]
    public Task ReportsWhenTheLocalFunctionThatLogsNeverRuns(string statements) =>
        AnalyzerVerifier<MatchWithoutLoggingAnalyzer, MatchWithoutLoggingCodeFixProvider>.VerifyDiagnosticAsync(Usings + Program + @"
    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                " + statements + @"
                return [|Prelude.Left<Error, int>(left)|];
            },
            Right: value => Prelude.Right<Error, int>(value));
}", "TFP002", "CS8321");

    [Theory]
    [InlineData("void Log() => _logger.LogWarning(\"Failure\"); Log();")]
    [InlineData("void Log() => _logger.LogWarning(\"Failure\"); void Later() => Log(); Later();")]
    [InlineData("void Log() => _logger.LogWarning(\"Failure\"); Run(Log);")]
    [InlineData("System.Action log = () => _logger.LogWarning(\"Failure\"); void Later() => log(); Later();")]
    public Task DoesNotReportWhenTheLocalFunctionThatLogsIsCalled(string statements) =>
        VerifyNoDiagnosticAsync(Usings + Program + @"
    private static void Run(System.Action action) => action();

    public Either<Error, int> Handle(Either<Error, int> result) =>
        result.Match(
            Left: left =>
            {
                " + statements + @"
                return Prelude.Left<Error, int>(left);
            },
            Right: value => Prelude.Right<Error, int>(value));
}");
}
