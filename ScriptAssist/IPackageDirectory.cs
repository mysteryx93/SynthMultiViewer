namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Lists the script packages installed beside the native plugins.
/// </summary>
public interface IPackageDirectory
{
    /// <summary>
    /// Gets the import names of installed packages. Reads disk; the caller runs this off the UI thread.
    /// </summary>
    IReadOnlyList<string> Packages(CancellationToken token);
}
