namespace HanumanInstitute.ScriptAssist.Tests;

/// <summary>
/// Lists settable installed package names and counts how often they are read.
/// </summary>
internal class FakePackageDirectory(params IReadOnlyList<string> names) : IPackageDirectory
{
    public IReadOnlyList<string> Names { get; set; } = names;

    public int Reads { get; private set; }

    public IReadOnlyList<string> Packages(CancellationToken token)
    {
        Reads++;
        return Names;
    }
}
