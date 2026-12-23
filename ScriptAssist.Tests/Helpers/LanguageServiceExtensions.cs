namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Lets synchronous headless assertions supply text and a catalog directly to the analysis path.
/// </summary>
internal static class LanguageServiceExtensions
{
    /// <summary>
    /// Analyzes a snapshot with the test's catalog and waits for the result.
    /// </summary>
    public static Reply Analyze(this LanguageService service, string text, int caret, IReadOnlyList<Symbol> native,
        CancellationToken token = default, string? documentPath = null, bool completions = true) =>
        service.AnalyzeAsync(text, caret, native, token, documentPath, completions).GetAwaiter().GetResult();

    /// <summary>
    /// Prepares and binds document text.
    /// </summary>
    public static DocumentBindings Bind(this ILanguage language, string text, IReadOnlyList<Symbol> catalog,
        CancellationToken token, string? documentPath = null) =>
        language.Bind(PreparedDocument.Create(text, language.Lexer, token, language), catalog, token, documentPath);
}
