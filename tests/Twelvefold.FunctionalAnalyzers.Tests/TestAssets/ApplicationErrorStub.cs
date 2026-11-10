using System.Diagnostics.CodeAnalysis;

namespace Twelvefold.Core.Functional;

[SuppressMessage("Usage", "CA1515:Consider making public types internal", Justification = "Analyzer test assets must mimic public API of Twelvefold.Core.")]
public sealed record ApplicationError(string Message, string? Code = null)
{
    public static ApplicationError FromException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return new ApplicationError(exception.Message, exception.GetType().Name);
    }

    public static ApplicationError Internal(string message) => new(message, "INTERNAL_ERROR");
}
