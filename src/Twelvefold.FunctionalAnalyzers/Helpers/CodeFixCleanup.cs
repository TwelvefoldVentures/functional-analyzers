using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Formatting;

namespace Twelvefold.FunctionalAnalyzers.Helpers;

internal static class CodeFixCleanup
{
    /// <summary>
    /// Formats the nodes a fix annotated. Done explicitly rather than relying on the host's
    /// post-processing, so the fix produces the same text in every host and in tests.
    /// </summary>
    public static Task<Document> FormatAsync(Document document, CancellationToken cancellationToken) =>
        Formatter.FormatAsync(document, Formatter.Annotation, options: null, cancellationToken);
}

/// <summary>
/// Writes type and member names in the shortest form that binds at a position, so generated code reads
/// like hand-written code: "Error" with a using for LanguageExt.Common, "Left" under using static
/// LanguageExt.Prelude, and qualified names otherwise.
/// </summary>
internal sealed class NameWriter
{
    private readonly SemanticModel _semanticModel;
    private readonly int _position;

    public NameWriter(SemanticModel semanticModel, int position)
    {
        _semanticModel = semanticModel;
        _position = position;
    }

    public Compilation Compilation => _semanticModel.Compilation;

    public string Type(ITypeSymbol type) => type.ToMinimalDisplayString(_semanticModel, _position);

    public string Type(string metadataName) =>
        Compilation.GetTypeByMetadataName(metadataName) is { } type
            ? Type(type)
            : "global::" + metadataName;

    /// <summary>A LanguageExt.Prelude member: bare when statically imported, otherwise qualified.</summary>
    public string PreludeMember(string name)
    {
        var staticallyImported = _semanticModel.LookupSymbols(_position, name: name)
            .Any(symbol => symbol.ContainingType?.ToDisplayString() == "LanguageExt.Prelude");

        return staticallyImported ? name : $"{Type("LanguageExt.Prelude")}.{name}";
    }
}
