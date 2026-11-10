using System.Diagnostics.CodeAnalysis;
using LanguageExt;
using static LanguageExt.Prelude;

namespace Twelvefold.Core.Functional;

[SuppressMessage("Usage", "CA1515:Consider making public types internal", Justification = "Analyzer test assets must mimic public API of Twelvefold.Core.")]
public static class FunctionalGuardrails
{
    public static Option<T> LogNone<T>(Exception? exception, string memberName, string? context = null)
        => Option<T>.None;

    public static OptionAsync<T> LogNoneAsync<T>(Exception? exception, string memberName, string? context = null)
        => Option<T>.None.ToAsync();

    public static Either<TLeft, TRight> LogLeft<TLeft, TRight>(TLeft payload, string memberName, string? context = null)
        => Left<TLeft, TRight>(payload);

    public static EitherAsync<TLeft, TRight> LogLeftAsync<TLeft, TRight>(TLeft payload, string memberName, string? context = null)
        => Left<TLeft, TRight>(payload).ToAsync();
}
