using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Twelvefold.FunctionalAnalyzers.Helpers;

/// <summary>
/// Recognizes LanguageExt types by metadata name, so one analyzer works against LanguageExt v4 and v5
/// without referencing either. Types that don't exist in a user's version simply never match.
/// </summary>
internal static class FunctionalTypeInspector
{
    public static readonly SymbolDisplayFormat FullyQualifiedFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes
    );

    private const string LanguageExtNamespace = "LanguageExt";

    /// <summary>
    /// Generic LanguageExt types that carry a failure channel, as "Name`Arity" metadata names.
    /// Both versions: Either, Option, Fin, Validation, Try, Eff.
    /// v4 only: Aff, TryAsync, TryOption, TryOptionAsync, EitherAsync, OptionAsync, Validation`3.
    /// v5 only: IO and the transformers (EitherT, OptionT, FinT, TryT, ValidationT).
    /// </summary>
    private static readonly HashSet<string> FunctionalTypeNames = new()
    {
        "Either`2", "Option`1", "Fin`1", "Validation`2", "Validation`3", "Try`1", "Eff`1", "Eff`2",
        "Aff`1", "Aff`2", "TryAsync`1", "TryOption`1", "TryOptionAsync`1", "EitherAsync`2", "OptionAsync`1",
        "IO`1", "EitherT`3", "OptionT`2", "FinT`2", "TryT`2", "ValidationT`3",
    };

    public static bool IsFunctionalType(ITypeSymbol? type) =>
        type is INamedTypeSymbol { IsGenericType: true } named
        && IsInLanguageExtNamespace(named)
        && FunctionalTypeNames.Contains(named.ConstructedFrom.MetadataName);

    public static bool IsEither(ITypeSymbol? type) => IsLanguageExtType(type, "Either`2");

    public static bool IsOption(ITypeSymbol? type) => IsLanguageExtType(type, "Option`1");

    public static bool IsFin(ITypeSymbol? type) => IsLanguageExtType(type, "Fin`1");

    /// <summary>LanguageExt.Common.Error, the shared error type in v4 and v5.</summary>
    public static bool IsLanguageExtError(ITypeSymbol? type) =>
        type is INamedTypeSymbol { Name: "Error" } named
        && named.ContainingNamespace?.ToDisplayString() == "LanguageExt.Common";

    /// <summary>True for any type declared in the LanguageExt namespace or below.</summary>
    public static bool IsAnyLanguageExtType(ITypeSymbol? type)
    {
        var ns = type?.ContainingNamespace?.ToDisplayString();
        return ns is not null
            && (ns == LanguageExtNamespace || ns.StartsWith(LanguageExtNamespace + ".", System.StringComparison.Ordinal));
    }

    /// <summary>A functional type, or a Task/ValueTask of one.</summary>
    public static bool ReturnsFunctionalType(ITypeSymbol? type) =>
        IsFunctionalType(type)
        || (TryUnwrapTaskLike(type, out _, out var inner) && IsFunctionalType(inner));

    public static bool TryUnwrapTaskLike(ITypeSymbol? type, out INamedTypeSymbol? wrapper, out ITypeSymbol? innerType)
    {
        if (type is INamedTypeSymbol { IsGenericType: true, TypeArguments.Length: 1 } named && IsTaskWrapper(named))
        {
            wrapper = named;
            innerType = named.TypeArguments[0];
            return true;
        }

        wrapper = null;
        innerType = null;
        return false;
    }

    public static bool IsTaskWrapper(INamedTypeSymbol symbol) =>
        symbol.ConstructedFrom.MetadataName is "Task`1" or "ValueTask`1"
        && symbol.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks";

    /// <summary>
    /// Return type of the nearest enclosing method, accessor, local function or lambda at a position.
    /// </summary>
    public static ITypeSymbol? GetEnclosingReturnType(SemanticModel semanticModel, int position, System.Threading.CancellationToken cancellationToken) =>
        semanticModel.GetEnclosingSymbol(position, cancellationToken) switch
        {
            IMethodSymbol method => method.ReturnType,
            IPropertySymbol property => property.Type,
            _ => null,
        };

    private static bool IsLanguageExtType(ITypeSymbol? type, string metadataName) =>
        type is INamedTypeSymbol { IsGenericType: true } named
        && IsInLanguageExtNamespace(named)
        && named.ConstructedFrom.MetadataName == metadataName;

    private static bool IsInLanguageExtNamespace(INamedTypeSymbol type) =>
        type.ContainingType is null && type.ContainingNamespace?.ToDisplayString() == LanguageExtNamespace;
}
