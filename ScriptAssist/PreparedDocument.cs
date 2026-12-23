namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Masked and quoted buffers plus the statement list from one scan of the masked text.
/// </summary>
internal record PreparedDocument(
    LexedBuffer Masked,
    string Quoted,
    IReadOnlyList<StatementScanner.Span> Statements,
    bool[] Joins)
{
    public static PreparedDocument Create(string text, LexerOptions lexer, CancellationToken token = default,
        ILanguage? language = null)
    {
        var (masked, quoted) = BufferLexer.MaskViews(text, lexer, token);
        var statements = StatementScanner.ScanWithJoins(masked.Code, token, language, out var joins);
        return new(masked, quoted, statements, joins);
    }
}
