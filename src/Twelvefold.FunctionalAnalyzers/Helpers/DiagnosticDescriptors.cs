using Microsoft.CodeAnalysis;

namespace Twelvefold.FunctionalAnalyzers.Helpers;

internal static class DiagnosticDescriptors
{
    private const string Category = "FunctionalPatterns";
    private const string HelpBase = "https://github.com/TwelvefoldVentures/functional-analyzers/blob/main/docs/rules/";

    public static DiagnosticDescriptor ThrowInFunctionalReturn { get; } = new(
        id: RuleIdentifiers.ThrowInFunctionalReturn,
        title: "Avoid throwing inside functional return types",
        messageFormat: "Do not throw inside a member that returns a LanguageExt type; return a failure instead",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Members that return a LanguageExt type with a failure channel (Either, Option, Fin, Validation, Try, Eff, IO and others) should report failures through that channel. A throw bypasses it, so callers that handle the returned value never see the error.",
        helpLinkUri: HelpBase + RuleIdentifiers.ThrowInFunctionalReturn + ".md"
    );

    public static DiagnosticDescriptor MatchWithoutLogging { get; } = new(
        id: RuleIdentifiers.MatchWithoutLogging,
        title: "Log before returning Left from Match",
        messageFormat: "Left branch must log before returning",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Match branches returning Left must log to avoid silent failures.",
        helpLinkUri: HelpBase + RuleIdentifiers.MatchWithoutLogging + ".md"
    );

    public static DiagnosticDescriptor BlockingTaskWait { get; } = new(
        id: RuleIdentifiers.BlockingTaskWait,
        title: "Avoid blocking on LanguageExt tasks",
        messageFormat: "Do not block on a task that produces a LanguageExt value; await it instead",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Blocking with .Result, .Wait() or .GetAwaiter().GetResult() on a Task or ValueTask of a LanguageExt type risks deadlocks and thread-pool starvation. Await it instead.",
        helpLinkUri: HelpBase + RuleIdentifiers.BlockingTaskWait + ".md"
    );

    public static DiagnosticDescriptor TestMethodNaming { get; } = new(
        id: RuleIdentifiers.TestMethodNaming,
        title: "Test methods should use PascalCase without underscores",
        messageFormat: "Test method '{0}' should use PascalCase without underscores",
        category: "Naming",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: false,
        description: "Optional house-style rule, off by default. Test methods (xUnit, NUnit, MSTest) use PascalCase names without underscores. Turn it on with dotnet_diagnostic.TFT001.severity = warning.",
        helpLinkUri: HelpBase + RuleIdentifiers.TestMethodNaming + ".md"
    );
}
