using Microsoft.CodeAnalysis;

namespace Twelvefold.FunctionalAnalyzers.Helpers;

internal static class FunctionalTypeInspector
{
    public static readonly SymbolDisplayFormat FullyQualifiedFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes
    );

    private static readonly SymbolDisplayFormat FullyQualifiedWithoutGenericsFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.None,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes
    );

    public static bool IsLanguageExtEither(ITypeSymbol? type) => MatchesMetadata(type, "global::LanguageExt.Either", 2);

    public static bool IsLanguageExtOption(ITypeSymbol? type) => MatchesMetadata(type, "global::LanguageExt.Option", 1);

    public static bool IsLanguageExtTryAsync(ITypeSymbol? type) => MatchesMetadata(type, "global::LanguageExt.TryAsync", 1);

    public static bool IsLanguageExtEitherAsync(ITypeSymbol? type) => MatchesMetadata(type, "global::LanguageExt.EitherAsync", 2);

    public static bool IsLanguageExtOptionAsync(ITypeSymbol? type) => MatchesMetadata(type, "global::LanguageExt.OptionAsync", 1);

    public static bool ReturnsFunctionalType(ITypeSymbol? type)
    {
        if (type is null)
        {
            return false;
        }

        if (IsLanguageExtEither(type) || IsLanguageExtOption(type) || IsLanguageExtTryAsync(type) || IsLanguageExtEitherAsync(type) || IsLanguageExtOptionAsync(type))
        {
            return true;
        }

        if (TryUnwrapTaskLike(type, out _, out var inner) && inner is not null)
        {
            return ReturnsFunctionalType(inner);
        }

        return false;
    }

    public static bool TryUnwrapTaskLike(ITypeSymbol type, out INamedTypeSymbol? wrapper, out ITypeSymbol? innerType)
    {
        if (type is INamedTypeSymbol named && IsTaskWrapper(named))
        {
            wrapper = named;
            innerType = named.TypeArguments.Length > 0 ? named.TypeArguments[0] : null;
            return true;
        }

        wrapper = null;
        innerType = null;
        return false;
    }

    private static bool IsTaskWrapper(INamedTypeSymbol symbol)
    {
        var metadata = symbol.ConstructedFrom.ToDisplayString(FullyQualifiedFormat);
        return metadata is "global::System.Threading.Tasks.Task<>"
            or "global::System.Threading.Tasks.Task<TResult>"
            or "global::System.Threading.Tasks.ValueTask<>"
            or "global::System.Threading.Tasks.ValueTask<TResult>";
    }

    private static bool MatchesMetadata(ITypeSymbol? type, string expected, int expectedArity)
    {
        if (type is null)
        {
            return false;
        }

        if (type is INamedTypeSymbol named && named.IsGenericType)
        {
            var metadata = named.ConstructedFrom.ToDisplayString(FullyQualifiedWithoutGenericsFormat);
            return metadata == expected && named.ConstructedFrom.Arity == expectedArity;
        }

        return false;
    }
}
