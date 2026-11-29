using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Twelvefold.FunctionalAnalyzers.Helpers;

namespace Twelvefold.FunctionalAnalyzers.CodeFixes;

/// <summary>
/// The TFP001 fix for a member that returns an <c>Option</c>: "Return None", which drops the exception. It is applied
/// one throw at a time, with its title in view, so this provider has no Fix All provider. An IDE then doesn't list
/// Fix All for it, and <c>dotnet format</c> skips it. Everything else about the fix (where it is offered, the Task
/// and ValueTask wrapping, the compile check) is shared with <see cref="ThrowInFunctionalReturnCodeFixProvider"/>.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(ThrowInOptionReturnCodeFixProvider))]
[Shared]
public sealed class ThrowInOptionReturnCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(RuleIdentifiers.ThrowInFunctionalReturn);

    public override FixAllProvider? GetFixAllProvider() => null;

    public override Task RegisterCodeFixesAsync(CodeFixContext context) =>
        ThrowInFunctionalReturnCodeFixProvider.RegisterAsync(context, returnNone: true);
}
