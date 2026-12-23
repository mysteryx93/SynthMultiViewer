namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Identifies the declaration behind an explorer row.
/// </summary>
internal record BrowseOrigin
{
    private BrowseOrigin(BrowseOriginKind kind, string? module = null, string? import = null)
    {
        Kind = kind;
        Module = module;
        Import = import;
    }

    /// <summary>
    /// Gets the origin of catalog functions.
    /// </summary>
    public static BrowseOrigin Native { get; } = new(BrowseOriginKind.Native);

    /// <summary>
    /// Gets the origin of functions declared in the browsed document.
    /// </summary>
    public static BrowseOrigin Document { get; } = new(BrowseOriginKind.Document);

    /// <summary>
    /// Creates the origin of a function in the script module <paramref name="id"/>, which a document must first
    /// reach by importing the package <paramref name="import"/> unless that is null.
    /// </summary>
    public static BrowseOrigin Script(string id, string? import) => new(BrowseOriginKind.Module, id, import);

    /// <summary>
    /// Gets where the function is declared.
    /// </summary>
    public BrowseOriginKind Kind { get; }

    /// <summary>
    /// Gets the id of the declaring script module, or null outside script modules.
    /// </summary>
    public string? Module { get; }

    /// <summary>
    /// Gets the package to import when the document has not done so, or null.
    /// </summary>
    public string? Import { get; }
}
