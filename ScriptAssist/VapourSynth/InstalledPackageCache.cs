namespace HanumanInstitute.ScriptAssist.VapourSynth;

/// <summary>
/// Keeps the installed package names, and rendered explorer packages under one byte budget, evicting the least
/// recently used.
/// </summary>
internal class InstalledPackageCache
{
    private const long ByteLimit = 4 * 1024 * 1024;
    private readonly Lock _gate = new();
    private readonly Dictionary<(string? DocumentPath, string Name), LinkedListNode<Entry>> _entries = [];
    private readonly LinkedList<Entry> _order = [];
    private long _bytes;
    private int _version;
    private IReadOnlyList<string>? _names;

    /// <summary>
    /// Gets the revision that a package must be loaded under to be stored.
    /// </summary>
    public int Version => Volatile.Read(ref _version);

    /// <summary>
    /// Gets the installed package names, or null until they are listed.
    /// </summary>
    public IReadOnlyList<string>? Names => Volatile.Read(ref _names);

    /// <summary>
    /// Stores the package names unless the cache was cleared after <paramref name="version"/> was read.
    /// </summary>
    public void SetNames(IReadOnlyList<string> names, int version)
    {
        lock (_gate)
        {
            _names = version == _version ? names : _names;
        }
    }

    /// <summary>
    /// Finds a package, including a remembered failure to resolve it.
    /// </summary>
    public bool TryGet(string? documentPath, string name, out Package? package)
    {
        lock (_gate)
        {
            var found = _entries.TryGetValue((documentPath, name), out var node);
            if (found)
            {
                _order.Remove(node!);
                _order.AddFirst(node!);
            }

            package = node?.Value.Package;
            return found;
        }
    }

    /// <summary>
    /// Stores a package unless the cache was cleared after <paramref name="version"/> was read.
    /// </summary>
    public void Add(string? documentPath, string name, Package? package, int version)
    {
        var key = (documentPath, name);
        var bytes = Size(documentPath, name, package);
        lock (_gate)
        {
            if (version != _version || bytes > ByteLimit || _entries.ContainsKey(key))
            {
                return;
            }

            while (_bytes + bytes > ByteLimit && _order.Last is { } oldest)
            {
                _entries.Remove(oldest.Value.Key);
                _order.RemoveLast();
                _bytes -= oldest.Value.Bytes;
            }

            _entries.Add(key, _order.AddFirst(new Entry(key, package, bytes)));
            _bytes += bytes;
        }
    }

    /// <summary>
    /// Drops every package and rejects those still loading.
    /// </summary>
    public void Clear()
    {
        lock (_gate)
        {
            _version++;
            _names = null;
            _entries.Clear();
            _order.Clear();
            _bytes = 0;
        }
    }

    private static long Size(string? documentPath, string name, Package? package)
    {
        var bytes = 64 + ((long)name.Length + (documentPath?.Length ?? 0)) * sizeof(char);
        if (package != null)
        {
            bytes += ((long)package.Path.Length + (package.Group.Tip?.Length ?? 0)) * sizeof(char);
            foreach (var row in package.Group.Functions)
            {
                bytes += 64 + ((long)row.Name.Length + row.Signature.Length + row.InsertText.Length) * sizeof(char);
            }
        }

        return bytes;
    }

    /// <summary>
    /// A resolved package path and its explorer rows.
    /// </summary>
    internal record Package(string Path, BrowseGroup Group);

    private record Entry((string? DocumentPath, string Name) Key, Package? Package, long Bytes);
}
