namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// A language implementation paired with its symbol catalog.
/// </summary>
internal class LanguageProfile
{
    /// <summary>
    /// Pairs a language with its catalog and analysis service.
    /// </summary>
    public LanguageProfile(ILanguage language, CatalogCache catalog)
    {
        Catalog = catalog.CheckNotNull();
        Service = new LanguageService(language.CheckNotNull(), catalog);
    }

    /// <summary>
    /// Gets the catalog cache for this profile.
    /// </summary>
    public CatalogCache Catalog { get; }

    /// <summary>
    /// Gets the shared language service for this profile.
    /// </summary>
    public LanguageService Service { get; }
}
