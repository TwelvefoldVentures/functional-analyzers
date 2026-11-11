using System;
using System.Threading.Tasks;
using LanguageExt;
using LanguageExt.Common;

namespace Smoke;

public sealed class Samples
{
    // TFP001
    public Either<Error, int> Throws() => throw new InvalidOperationException();

    // TFP002
    public Either<Error, int> Unlogged(Either<Error, int> result) =>
        result.Match(
            Left: left => Prelude.Left<Error, int>(left),
            Right: value => Prelude.Right<Error, int>(value));

    // TFP003
    public Option<int> Blocks(Task<Option<int>> task) => task.Result;

    // Not TFP003: a plain task is out of scope.
    public int PlainTask(Task<int> task) => task.Result;
}

public sealed class SampleTests
{
    // TFT001, only when turned on.
    [Xunit.Fact]
    public void Parse_Empty_ReturnsNone() { }
}
