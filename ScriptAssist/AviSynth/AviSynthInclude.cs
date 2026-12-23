using System.Collections.Immutable;

namespace HanumanInstitute.ScriptAssist.AviSynth;

/// <summary>
/// Stores file-local AviSynth overloads and import specifiers.
/// </summary>
internal class AviSynthInclude(ImmutableArray<Symbol> members, ImmutableArray<string> imports)
    : IncludeEntry, IIncludeParse<AviSynthInclude>
{
    /// <summary>
    /// Gets the overloads declared in the file.
    /// </summary>
    public ImmutableArray<Symbol> Members { get; } = members;

    /// <summary>
    /// Gets imports in source order.
    /// </summary>
    public ImmutableArray<string> Imports { get; } = imports;

    /// <inheritdoc />
    public override long Bytes { get; } = 64 + members.Sum(SymbolBytes) + imports.Sum(StringBytes);

    /// <inheritdoc />
    public static AviSynthInclude Parse(string text, LexerOptions lexer, CancellationToken token)
    {
        var (masked, quoted) = BufferLexer.MaskViews(text, lexer, token, trackLiterals: false);
        var clean = masked.Code;
        return new([..AviSynthFunctions.Spans(clean, quoted, token).Select(span => span.Symbol)],
            [..AviSynthFunctions.ImportSpecifiers(clean, quoted, token)]);
    }
}
