using Microsoft.CodeAnalysis;

namespace Twelvefold.FunctionalAnalyzers.Helpers;

/// <summary>
/// The rules' descriptors. They are <c>static readonly</c> fields, not properties: the release-tracking analyzer
/// (RS2000-RS2008) only sees a descriptor created in a field initializer, and checks AnalyzerReleases.*.md against
/// what it sees.
/// </summary>
internal static class DiagnosticDescriptors
{
    private const string Category = "FunctionalPatterns";
    private const string HelpBase = "https://github.com/TwelvefoldVentures/functional-analyzers/blob/main/docs/rules/";

    public static readonly DiagnosticDescriptor ThrowInFunctionalReturn = new(
        id: RuleIdentifiers.ThrowInFunctionalReturn,
        title: "Avoid throwing inside functional return types",
        messageFormat: "Do not throw inside {0} that returns a LanguageExt type; return a failure instead",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Members that return a LanguageExt type with a failure channel (Either, Option, Fin, Validation, Try, Eff, IO and others) should report failures through that channel. A throw bypasses it, so callers that handle the returned value never see the error.",
        helpLinkUri: HelpBase + RuleIdentifiers.ThrowInFunctionalReturn + ".md"
    );

    public static readonly DiagnosticDescriptor MatchWithoutLogging = new(
        id: RuleIdentifiers.MatchWithoutLogging,
        title: "Log before returning Left from Match",
        messageFormat: "Log before returning Left from Match",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Match branches returning Left must log to avoid silent failures.",
        helpLinkUri: HelpBase + RuleIdentifiers.MatchWithoutLogging + ".md"
    );

    public static readonly DiagnosticDescriptor BlockingTaskWait = new(
        id: RuleIdentifiers.BlockingTaskWait,
        title: "Avoid blocking on LanguageExt tasks",
        messageFormat: "Do not block on a task that produces a LanguageExt value; await it instead",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Blocking with .Result, .Wait() or .GetAwaiter().GetResult() on a Task or ValueTask of a LanguageExt type, or of an array, tuple or generic type built from one, risks deadlocks and thread-pool starvation. Await it instead.",
        helpLinkUri: HelpBase + RuleIdentifiers.BlockingTaskWait + ".md"
    );

    public static readonly DiagnosticDescriptor TestMethodNaming = new(
        id: RuleIdentifiers.TestMethodNaming,
        title: "Test method names should not contain underscores",
        messageFormat: "Test method '{0}' should not contain underscores",
        category: "Naming",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: false,
        description: "Optional house-style rule, off by default. Test method names (xUnit, NUnit, MSTest) contain no underscores. Turn it on with dotnet_diagnostic.TFT001.severity = warning.",
        helpLinkUri: HelpBase + RuleIdentifiers.TestMethodNaming + ".md"
    );
}
