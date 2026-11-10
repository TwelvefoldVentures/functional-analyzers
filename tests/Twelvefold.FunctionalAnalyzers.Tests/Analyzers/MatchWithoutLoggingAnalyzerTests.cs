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
    [Fact]
    public async Task ReportsWhenLeftBranchLacksLogging()
    {
        const string source = @"using System;
using LanguageExt;
using Microsoft.Extensions.Logging;
using Twelvefold.Core.Functional;

public class Sample
{
    private readonly ILogger<Sample> _logger;

    public Sample(ILogger<Sample> logger) => _logger = logger;

    public Either<ApplicationError, int> Handle(Either<ApplicationError, int> result)
        => result.Match(
            Left: left => [|Prelude.Left<ApplicationError, int>(left)|],
            Right: value => Prelude.Right<ApplicationError, int>(value));
}";

        await AnalyzerVerifier<MatchWithoutLoggingAnalyzer, MatchWithoutLoggingCodeFixProvider>
            .VerifyDiagnosticAsync(source).ConfigureAwait(true);
    }

    [Fact]
    public async Task CodeFixWrapsExpressionWithGuardrailHelper()
    {
        const string source = @"using System;
using LanguageExt;
using Microsoft.Extensions.Logging;
using Twelvefold.Core.Functional;

public class Sample
{
    private readonly ILogger<Sample> _logger;

    public Sample(ILogger<Sample> logger) => _logger = logger;

    public Either<ApplicationError, int> Handle(Either<ApplicationError, int> result)
        => result.Match(
            Left: left => [|Prelude.Left<ApplicationError, int>(left)|],
            Right: value => Prelude.Right<ApplicationError, int>(value));
}";

        const string fixedSource = @"using System;
using LanguageExt;
using Microsoft.Extensions.Logging;
using Twelvefold.Core.Functional;

public class Sample
{
    private readonly ILogger<Sample> _logger;

    public Sample(ILogger<Sample> logger) => _logger = logger;

    public Either<ApplicationError, int> Handle(Either<ApplicationError, int> result)
        => result.Match(
            Left: left => global::Twelvefold.Core.Functional.FunctionalGuardrails.LogLeft<ApplicationError, int>(left, ""Sample.Handle(LanguageExt.Either<Twelvefold.Core.Functional.ApplicationError, int>)""),
            Right: value => Prelude.Right<ApplicationError, int>(value));
}";

        await AnalyzerVerifier<MatchWithoutLoggingAnalyzer, MatchWithoutLoggingCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource).ConfigureAwait(true);
    }

    [Fact]
    public async Task CodeFixInsertsGuardrailWithinBlockLambda()
    {
        const string source = @"using System;
using LanguageExt;
using Microsoft.Extensions.Logging;
using Twelvefold.Core.Functional;

public class Sample
{
    private readonly ILogger<Sample> _logger;

    public Sample(ILogger<Sample> logger) => _logger = logger;

    public Either<ApplicationError, int> Handle(Either<ApplicationError, int> result)
        => result.Match(
            Left: left =>
            {
                return [|Prelude.Left<ApplicationError, int>(left)|];
            },
            Right: value => Prelude.Right<ApplicationError, int>(value));
}";

        const string fixedSource = @"using System;
using LanguageExt;
using Microsoft.Extensions.Logging;
using Twelvefold.Core.Functional;

public class Sample
{
    private readonly ILogger<Sample> _logger;

    public Sample(ILogger<Sample> logger) => _logger = logger;

    public Either<ApplicationError, int> Handle(Either<ApplicationError, int> result)
        => result.Match(
            Left: left =>
            {
                return global::Twelvefold.Core.Functional.FunctionalGuardrails.LogLeft<ApplicationError, int>(left, ""Sample.Handle(LanguageExt.Either<Twelvefold.Core.Functional.ApplicationError, int>)"");
            },
            Right: value => Prelude.Right<ApplicationError, int>(value));
}";

        await AnalyzerVerifier<MatchWithoutLoggingAnalyzer, MatchWithoutLoggingCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource).ConfigureAwait(true);
    }

    [Fact]
    public async Task DoesNotReportWhenLoggingPresent()
    {
        const string source = @"using System;
using LanguageExt;
using Microsoft.Extensions.Logging;
using Twelvefold.Core.Functional;

public class Sample
{
    private readonly ILogger<Sample> _logger;

    public Sample(ILogger<Sample> logger) => _logger = logger;

    public Either<ApplicationError, int> Handle(Either<ApplicationError, int> result)
        => result.Match(
            Left: left =>
            {
                _logger.LogWarning(""Failure"");
                return Prelude.Left<ApplicationError, int>(left);
            },
            Right: value => Prelude.Right<ApplicationError, int>(value));
}";

        await AnalyzerVerifier<MatchWithoutLoggingAnalyzer, MatchWithoutLoggingCodeFixProvider>
            .VerifyNoDiagnosticAsync(source).ConfigureAwait(true);
    }
}
