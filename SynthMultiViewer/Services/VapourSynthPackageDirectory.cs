using System.Threading;
using HanumanInstitute.ScriptAssist.Services;

namespace HanumanInstitute.SynthMultiViewer.Services;

/// <summary>
/// Lists the Python packages in the directories that resolve VapourSynth imports.
/// </summary>
internal class VapourSynthPackageDirectory(IFileSystemService files) : IPackageDirectory
{
    /// <inheritdoc />
    public IReadOnlyList<string> Packages(CancellationToken token) =>
        ScriptPackages.List(VapourSynthIncludeSource.SearchRoots(), files, token);
}
