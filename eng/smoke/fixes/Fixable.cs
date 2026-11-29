using System;
using System.Threading.Tasks;
using LanguageExt;
using LanguageExt.Common;
using Microsoft.Extensions.Logging;

namespace Smoke;

// One case per rule that its code fix can fix. eng/smoke.sh copies this file into a temporary project, builds it
// with the packed analyzer, runs "dotnet format analyzers" over it and builds again: every warning must be gone.
// Smoke.csproj leaves this folder out, so the file is never compiled or edited in place.
public sealed class Fixable
{
    private readonly ILogger _logger;

    public Fixable(ILogger logger) => _logger = logger;

    // TFP001: becomes a returned Left.
    public Either<Error, int> Throws() => throw new InvalidOperationException();

    // TFP001 on an Option: stays. "Return None" drops the exception, so its fix has no Fix All and dotnet format
    // skips it. It comes after the Either throw, because dotnet format starts TFP001's Fix All from the first throw.
    public Option<int> ThrowsOption() => throw new InvalidOperationException();

    // TFP002: gets a LogWarning call, because a logger is in scope.
    public Either<Error, int> Unlogged(Either<Error, int> result) =>
        result.Match(
            Left: left => Prelude.Left<Error, int>(left),
            Right: value => Prelude.Right<Error, int>(value));

    // TFP003: becomes an await, because the method is async.
    public async Task<Option<int>> Blocks(Task<Option<int>> task) => task.Result;
}

public sealed class FixableTests
{
    // TFT001 (turned on for this leg): renamed, together with its caller.
    [Xunit.Fact]
    public void Parse_Empty_ReturnsNone() { }

    public void Caller() => Parse_Empty_ReturnsNone();
}
