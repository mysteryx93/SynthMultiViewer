namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// One insertable function in a <see cref="BrowseGroup"/>.
/// </summary>
/// <param name="Name">Display name.</param>
/// <param name="Signature">Hint text.</param>
/// <param name="InsertText">Canonical call written at the caret.</param>
/// <param name="Offset">Header offset in the current buffer for This-file symbols, or null.</param>
/// <param name="Kind">Glyph kind. Functions stay <see cref="SymbolKind.Function"/>.</param>
public record BrowseFunction(string Name, string Signature, string InsertText, int? Offset = null,
    SymbolKind Kind = SymbolKind.Function)
{
    /// <summary>
    /// Gets where the function is declared, which decides whether a document can still call it.
    /// </summary>
    internal BrowseOrigin Origin { get; init; } = BrowseOrigin.Native;
}
