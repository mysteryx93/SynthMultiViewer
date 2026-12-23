using HanumanInstitute.ScriptAssist.AviSynth;
using HanumanInstitute.ScriptAssist.VapourSynth;

namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Holds the VapourSynth and AviSynth language services and their catalogs.
/// </summary>
public class ScriptLanguageFactory : IScriptLanguageFactory
{
    private readonly Dictionary<ScriptLanguage, LanguageProfile> _profiles;

    /// <summary>
    /// Creates the built-in VapourSynth and AviSynth profiles.
    /// </summary>
    public ScriptLanguageFactory(
        IVapourSynthNativeCatalog vapoursynth,
        IAviSynthNativeCatalog avisynth,
        IScriptDirectory avisynthAutoload,
        IIncludeSource? vapoursynthIncludes = null,
        IIncludeSource? avisynthIncludes = null,
        IPackageDirectory? vapoursynthPackages = null)
    {
        vapoursynth.CheckNotNull();
        avisynth.CheckNotNull();
        avisynthAutoload.CheckNotNull();
        _profiles = new()
        {
            [ScriptLanguage.VapourSynth] = new(new VapourSynthLanguage(vapoursynthIncludes, vapoursynthPackages),
                new CatalogCache(new VapourSynthSymbolSource(vapoursynth))),
            [ScriptLanguage.AviSynth] = new(new AviSynthLanguage(avisynthIncludes),
                new CatalogCache(new AviSynthSymbolSource(avisynth, avisynthAutoload, avisynthIncludes)))
        };
    }

    /// <inheritdoc />
    public bool IsEnabled { get; set; } = true;

    /// <inheritdoc />
    public ILanguageService? Create(ScriptLanguage language) => IsEnabled ? _profiles[language].Service : null;

    /// <inheritdoc />
    public void Configure(ScriptLanguage language, string catalogKey)
    {
        catalogKey.CheckNotNull();
        var profile = _profiles[language];
        if (profile.Catalog.Configure(catalogKey, enumerate: IsEnabled))
        {
            profile.Service.Invalidate();
        }
    }

    /// <inheritdoc />
    public virtual void Refresh()
    {
        foreach (var profile in _profiles.Values)
        {
            profile.Catalog.Refresh();
            profile.Service.Invalidate();
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<BrowseGroup>> BrowseAsync(ScriptLanguage language, string text,
        CancellationToken cancellationToken, string? documentPath = null) =>
        _profiles[language].Service.BrowseAsync(text, cancellationToken, documentPath);

    /// <inheritdoc />
    public Task<InsertionPlan?> PlanInsertAsync(ScriptLanguage language, BrowseFunction function, string text, int caret,
        CancellationToken cancellationToken, string? documentPath = null) =>
        _profiles[language].Service.PlanInsertAsync(function, text, caret, cancellationToken, documentPath);
}
