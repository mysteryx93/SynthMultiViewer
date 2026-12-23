namespace HanumanInstitute.SynthMultiViewer.ViewModels;

/// <summary>
/// A recently opened script shown on the empty-canvas start surface.
/// </summary>
public class RecentFileItem(string path, string name)
{
    /// <summary>
    /// Gets the full path used to reopen the script.
    /// </summary>
    public string Path { get; } = path;

    /// <summary>
    /// Gets the file name shown on the start surface.
    /// </summary>
    public string Name { get; } = name;
}
