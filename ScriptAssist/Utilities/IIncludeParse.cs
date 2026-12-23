namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Parses one included file without resolving any of its dependencies.
/// </summary>
internal interface IIncludeParse<TEntry> where TEntry : IncludeEntry
{
    /// <summary>
    /// Reads file-local declarations using the language's lexer.
    /// </summary>
    static abstract TEntry Parse(string text, LexerOptions lexer, CancellationToken token);
}
