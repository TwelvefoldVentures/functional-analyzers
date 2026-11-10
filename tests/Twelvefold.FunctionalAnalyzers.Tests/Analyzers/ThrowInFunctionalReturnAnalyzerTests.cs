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
    [Fact]
    public async Task ReportsDiagnosticWhenThrowingInsideEither()
    {
        const string source = @"using System;
using LanguageExt;
using Twelvefold.Core.Functional;

public class Sample
{
    public Either<ApplicationError, int> Run()
    {
        [|throw new InvalidOperationException();|]
    }
}";

        await AnalyzerVerifier<ThrowInFunctionalReturnAnalyzer, ThrowInFunctionalReturnCodeFixProvider>
            .VerifyDiagnosticAsync(source).ConfigureAwait(true);
    }

    [Fact]
    public async Task CodeFixConvertsThrowIntoLeft()
    {
        const string source = @"using System;
using LanguageExt;
using Twelvefold.Core.Functional;

public class Sample
{
    public Either<ApplicationError, int> Run()
    {
        [|throw new InvalidOperationException();|]
    }
}";

        const string fixedSource = @"using System;
using LanguageExt;
using Twelvefold.Core.Functional;

public class Sample
{
    public Either<ApplicationError, int> Run()
    {
        return global::Twelvefold.Core.Functional.FunctionalGuardrails.LogLeft<global::Twelvefold.Core.Functional.ApplicationError, int>(global::Twelvefold.Core.Functional.ApplicationError.FromException(new InvalidOperationException()), ""Sample.Run()"");
    }
}";

        await AnalyzerVerifier<ThrowInFunctionalReturnAnalyzer, ThrowInFunctionalReturnCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource).ConfigureAwait(true);
    }

    [Fact]
    public async Task DoesNotReportWhenLeftAlreadyUsed()
    {
        const string source = @"using System;
using LanguageExt;
using Twelvefold.Core.Functional;

public class Sample
{
    public Either<ApplicationError, int> Run()
    {
        return Prelude.Left<ApplicationError, int>(ApplicationError.Internal(""fail""));
    }
}";

        await AnalyzerVerifier<ThrowInFunctionalReturnAnalyzer, ThrowInFunctionalReturnCodeFixProvider>
            .VerifyNoDiagnosticAsync(source).ConfigureAwait(true);
    }

    [Fact]
    public async Task CodeFixConvertsThrowExpressionBody()
    {
        const string source = @"using System;
using LanguageExt;
using Twelvefold.Core.Functional;

public class Sample
{
    public Either<ApplicationError, int> Run() => [|throw new InvalidOperationException()|];
}";

        const string fixedSource = @"using System;
using LanguageExt;
using Twelvefold.Core.Functional;

public class Sample
{
    public Either<ApplicationError, int> Run() => global::Twelvefold.Core.Functional.FunctionalGuardrails.LogLeft<global::Twelvefold.Core.Functional.ApplicationError, int>(global::Twelvefold.Core.Functional.ApplicationError.FromException(new InvalidOperationException()), ""Sample.Run()"");
}";

        await AnalyzerVerifier<ThrowInFunctionalReturnAnalyzer, ThrowInFunctionalReturnCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource).ConfigureAwait(true);
    }

    [Fact]
    public async Task CodeFixWrapsTaskOfEitherWithFromResult()
    {
        const string source = @"using System;
using System.Threading.Tasks;
using LanguageExt;
using Twelvefold.Core.Functional;

public class Sample
{
    public Task<Either<ApplicationError, int>> Run()
    {
        [|throw new InvalidOperationException();|]
    }
}";

        const string fixedSource = @"using System;
using System.Threading.Tasks;
using LanguageExt;
using Twelvefold.Core.Functional;

public class Sample
{
    public Task<Either<ApplicationError, int>> Run()
    {
        return global::System.Threading.Tasks.Task.FromResult<global::LanguageExt.Either<global::Twelvefold.Core.Functional.ApplicationError, int>>(global::Twelvefold.Core.Functional.FunctionalGuardrails.LogLeft<global::Twelvefold.Core.Functional.ApplicationError, int>(global::Twelvefold.Core.Functional.ApplicationError.FromException(new InvalidOperationException()), ""Sample.Run()""));
    }
}";

        await AnalyzerVerifier<ThrowInFunctionalReturnAnalyzer, ThrowInFunctionalReturnCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource).ConfigureAwait(true);
    }

    [Fact]
    public async Task CodeFixWrapsValueTaskOfOptionWithFromResult()
    {
        const string source = @"using System;
using System.Threading.Tasks;
using LanguageExt;
using Twelvefold.Core.Functional;

public class Sample
{
    public ValueTask<Option<ApplicationError>> Run()
    {
        [|throw new InvalidOperationException();|]
    }
}";

        const string fixedSource = @"using System;
using System.Threading.Tasks;
using LanguageExt;
using Twelvefold.Core.Functional;

public class Sample
{
    public ValueTask<Option<ApplicationError>> Run()
    {
        return global::System.Threading.Tasks.ValueTask.FromResult<global::LanguageExt.Option<global::Twelvefold.Core.Functional.ApplicationError>>(global::Twelvefold.Core.Functional.FunctionalGuardrails.LogNone<global::Twelvefold.Core.Functional.ApplicationError>(new InvalidOperationException(), ""Sample.Run()""));
    }
}";

        await AnalyzerVerifier<ThrowInFunctionalReturnAnalyzer, ThrowInFunctionalReturnCodeFixProvider>
            .VerifyCodeFixAsync(source, fixedSource).ConfigureAwait(true);
    }

}
