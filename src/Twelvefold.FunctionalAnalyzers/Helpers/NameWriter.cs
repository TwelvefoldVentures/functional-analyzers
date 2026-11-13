using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Twelvefold.FunctionalAnalyzers.Helpers;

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

    /// <summary>
    /// A type written where it is the receiver of a member access, as in <c>Error.New(…)</c>. There a member with
    /// the same name (a property called Error) wins over the type, so the short form is used only when it binds to
    /// the type; otherwise the name is fully qualified.
    /// </summary>
    public string Receiver(ITypeSymbol type)
    {
        var name = Type(type);
        var bound = _semanticModel.GetSpeculativeSymbolInfo(
            _position,
            SyntaxFactory.ParseExpression(name),
            SpeculativeBindingOption.BindAsExpression).Symbol;

        return SymbolEqualityComparer.Default.Equals(bound, type)
            ? name
            : type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    }

    public string Receiver(string metadataName) =>
        Compilation.GetTypeByMetadataName(metadataName) is { } type
            ? Receiver(type)
            : "global::" + metadataName;

    /// <summary>
    /// A LanguageExt.Prelude member: bare when the name means only Prelude's member here, otherwise qualified.
    /// When another <c>using static</c> or the type itself also has a member with that name, the bare call is
    /// ambiguous (CS0121) or binds to the other one.
    /// </summary>
    public string PreludeMember(string name)
    {
        var symbols = _semanticModel.LookupSymbols(_position, name: name);
        var onlyPrelude = !symbols.IsEmpty
            && symbols.All(symbol => symbol.ContainingType?.ToDisplayString() == "LanguageExt.Prelude");

        return onlyPrelude ? name : $"{Receiver("LanguageExt.Prelude")}.{name}";
    }

    /// <summary>An identifier as it has to be written in code: a reserved word gets its <c>@</c> ("@event").</summary>
    public static string Identifier(string name) =>
        SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;
}
