namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Provides completions, insight, and hover without evaluating editor text.
/// </summary>
public interface ILanguageService
{
    /// <summary>
    /// Analyzes a snapshot; callers must discard replies after editor state changes.
    /// </summary>
    /// <param name="text">The document text.</param>
    /// <param name="caret">The caret offset in <paramref name="text"/>.</param>
    /// <param name="cancellationToken">Cancels the wait for the reply.</param>
    /// <param name="documentPath">The document's path, or null when it is unsaved.</param>
    /// <param name="completions">False skips completion items when only insight and hover are shown.</param>
    Task<Reply> GetAsync(string text, int caret, CancellationToken cancellationToken, string? documentPath = null,
        bool completions = true);
}
