namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Creates language services and refreshes injected catalogs.
/// </summary>
public interface IScriptLanguageFactory
{
    /// <summary>
    /// Gets or sets whether <see cref="Create"/> may return a service.
    /// Catalog <c>Refresh</c> still enumerates while this is false.
    /// </summary>
    bool IsEnabled { get; set; }

    /// <summary>
    /// Returns the shared service for <paramref name="language"/>, or null when
    /// <see cref="IsEnabled"/> is false.
    /// </summary>
    ILanguageService? Create(ScriptLanguage language);

    /// <summary>
    /// Updates the catalog key for <paramref name="language"/>. Enumeration runs only when
    /// <see cref="IsEnabled"/> is true.
    /// </summary>
    void Configure(ScriptLanguage language, string catalogKey);

    /// <summary>
    /// Forces every registered catalog to enumerate again, including while
    /// <see cref="IsEnabled"/> is false.
    /// </summary>
    void Refresh();

    /// <summary>
    /// Builds explorer groups for <paramref name="language"/>. Works while
    /// <see cref="IsEnabled"/> is false; <see cref="Create"/> still returns null.
    /// </summary>
    Task<IReadOnlyList<BrowseGroup>> BrowseAsync(ScriptLanguage language, string text,
        CancellationToken cancellationToken, string? documentPath = null);

    /// <summary>
    /// Plans how a browsed function is written at the caret of the current document, including the import it needs.
    /// Returns null when the document cannot call the function there, for instance because its module name was reused.
    /// </summary>
    Task<InsertionPlan?> PlanInsertAsync(ScriptLanguage language, BrowseFunction function, string text, int caret,
        CancellationToken cancellationToken, string? documentPath = null);
}
