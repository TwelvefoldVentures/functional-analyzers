using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Twelvefold.FunctionalAnalyzers.Helpers;

/// <summary>
/// Recognizes LanguageExt types by metadata name, so one analyzer works against LanguageExt v4 and v5
/// without referencing either. Types that don't exist in a user's version simply never match.
/// </summary>
internal static class FunctionalTypeInspector
{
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
        UnwrapNullable(type) is INamedTypeSymbol { IsGenericType: true } named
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
        // A type parameter's containing namespace is that of the method or class that declares it, so "T" in a
        // helper written in namespace LanguageExt.Something would pass the test below. It is never a LanguageExt
        // type, whatever its constraints: like a class derived from one, it is only known by its own name.
        var unwrapped = UnwrapNullable(type);
        return unwrapped is not ITypeParameterSymbol && IsInLanguageExtNamespaceOrBelow(unwrapped);
    }

    /// <summary>
    /// True for a LanguageExt type (see <see cref="IsAnyLanguageExtType"/>) or a type built from one: an array of
    /// one, or a generic type with one among its type arguments, at any depth. That covers collections and tuples
    /// (<c>Either&lt;L, R&gt;[]</c>, <c>List&lt;Option&lt;A&gt;&gt;</c>, <c>(Fin&lt;A&gt;, int)</c>) and a type nested in
    /// such a generic type. A type parameter isn't one here either, wherever it stands.
    /// </summary>
    public static bool HoldsLanguageExtType(ITypeSymbol? type) =>
        type switch
        {
            IArrayTypeSymbol array => HoldsLanguageExtType(array.ElementType),
            INamedTypeSymbol named => IsAnyLanguageExtType(named)
                || named.TypeArguments.Any(HoldsLanguageExtType)
                || HoldsLanguageExtType(named.ContainingType),
            _ => false,
        };

    /// <summary>A functional type, or a Task/ValueTask of one.</summary>
    public static bool ReturnsFunctionalType(ITypeSymbol? type) =>
        IsFunctionalType(type)
        || (TryUnwrapTaskLike(type, out _, out var inner) && IsFunctionalType(inner));

    /// <summary>
    /// <c>Task&lt;T&gt;</c> or <c>ValueTask&lt;T&gt;</c>, and its T. A nullable ValueTask
    /// (<c>ValueTask&lt;Option&lt;int&gt;&gt;?</c>, a <c>Nullable&lt;T&gt;</c> around the struct) counts like a
    /// nullable Task, which is the same type as the Task.
    /// </summary>
    public static bool TryUnwrapTaskLike(ITypeSymbol? type, out INamedTypeSymbol? wrapper, out ITypeSymbol? innerType)
    {
        if (UnwrapNullable(type) is INamedTypeSymbol { IsGenericType: true, TypeArguments.Length: 1 } named && IsTaskWrapper(named))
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
        && IsInTasksNamespace(symbol);

    /// <summary><c>ValueTask&lt;T&gt;</c>.</summary>
    public static bool IsValueTask(ITypeSymbol? type) =>
        type is INamedTypeSymbol { ConstructedFrom.MetadataName: "ValueTask`1" } named && IsInTasksNamespace(named);

    /// <summary><c>Task</c>, <c>Task&lt;T&gt;</c>, <c>ValueTask</c> or <c>ValueTask&lt;T&gt;</c>.</summary>
    public static bool IsAnyTask(ITypeSymbol? type) =>
        type is INamedTypeSymbol { Name: "Task" or "ValueTask" } named && IsInTasksNamespace(named);

    private static bool IsInTasksNamespace(INamedTypeSymbol symbol) =>
        symbol.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks";

    /// <summary>
    /// Return type of the nearest enclosing method, accessor, local function or lambda at a position. Code in a
    /// property is in one of its accessors (an expression-bodied property is its getter). A field or property
    /// initializer is in none of these, and gives null.
    /// </summary>
    public static ITypeSymbol? GetEnclosingReturnType(SemanticModel semanticModel, int position, System.Threading.CancellationToken cancellationToken) =>
        semanticModel.GetEnclosingSymbol(position, cancellationToken) is IMethodSymbol method ? method.ReturnType : null;

    /// <summary>True when <paramref name="ns"/> is <paramref name="root"/> or a namespace below it: "LanguageExt.Common" is under "LanguageExt", "LanguageExtras" isn't.</summary>
    public static bool IsNamespaceOrBelow(string? ns, string root) =>
        ns is not null && (ns == root || ns.StartsWith(root + ".", System.StringComparison.Ordinal));

    public static bool IsInLanguageExtNamespaceOrBelow(ISymbol? symbol) =>
        IsNamespaceOrBelow(symbol?.ContainingNamespace?.ToDisplayString(), LanguageExtNamespace);

    /// <summary>
    /// <c>T</c> for <c>Nullable&lt;T&gt;</c> (<c>Option&lt;int&gt;?</c>), otherwise the type itself. LanguageExt's types
    /// are structs or classes depending on the version (Either is a struct in v4 and a class in v5), so a nullable one
    /// must be recognized either way.
    /// </summary>
    public static ITypeSymbol? UnwrapNullable(ITypeSymbol? type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
            ? nullable.TypeArguments[0]
            : type;

    private static bool IsLanguageExtType(ITypeSymbol? type, string metadataName) =>
        UnwrapNullable(type) is INamedTypeSymbol { IsGenericType: true } named
        && IsInLanguageExtNamespace(named)
        && named.ConstructedFrom.MetadataName == metadataName;

    private static bool IsInLanguageExtNamespace(INamedTypeSymbol type) =>
        type.ContainingType is null && type.ContainingNamespace?.ToDisplayString() == LanguageExtNamespace;
}
