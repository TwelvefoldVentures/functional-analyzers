using Microsoft.CodeAnalysis;

namespace Twelvefold.FunctionalAnalyzers.Helpers;

internal static class DiagnosticDescriptors
{
    private const string Category = "FunctionalPatterns";

    public static DiagnosticDescriptor ThrowInFunctionalReturn { get; } = new(
        id: RuleIdentifiers.ThrowInFunctionalReturn,
        title: "Avoid throwing inside functional return types",
        messageFormat: "Do not use 'throw' inside members that return Either/Option/TryAsync",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Members returning LanguageExt functional types should surface failures through Either/Option/TryAsync instead of exceptions."
    );

    public static DiagnosticDescriptor MatchWithoutLogging { get; } = new(
        id: RuleIdentifiers.MatchWithoutLogging,
        title: "Log before returning Left from Match",
        messageFormat: "Left branch must log before returning",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Match branches returning Left must log to avoid silent failures."
    );

    public static DiagnosticDescriptor BlockingTaskWait { get; } = new(
        id: RuleIdentifiers.BlockingTaskWait,
        title: "Avoid blocking on LanguageExt tasks",
        messageFormat: "Do not call synchronous wait methods on LanguageExt tasks",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Use async pipelines instead of blocking on Task.Result or Task.Wait()."
    );

    public static DiagnosticDescriptor TestMethodNaming { get; } = new(
        id: RuleIdentifiers.TestMethodNaming,
        title: "Test methods should use PascalCase without underscores",
        messageFormat: "Test method '{0}' should use PascalCase without underscores",
        category: "TestQuality",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Test methods with [Fact] or [Theory] attributes must use PascalCase naming without underscores for consistency and readability."
    );
}
