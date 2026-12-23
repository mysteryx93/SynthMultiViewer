namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Remembers include resolutions and parsed exports until the next refresh,
/// with LRU bounds on path lookups and a byte cap on unpinned parsed files.
/// Lookups, publication, clearing, and version checks are synchronized; callers
/// keep file reading and parsing outside the lock.
/// </summary>
internal class IncludeCache<TEntry>(int pathLimit = IncludeCache<TEntry>.DefaultPathLimit)
    where TEntry : IncludeEntry
{
    private const int DefaultPathLimit = 256;
    private const int WorkingSetLimit = 8;
    private const long EntryByteLimit = 4 * 1024 * 1024;
    private const long PinByteLimit = 8 * 1024 * 1024;
    internal const int ImportDepthLimit = 128;
    internal const int ImportWorkLimit = 256;
    internal const int ImportGraphLimit = (WorkingSetLimit + 1) * ImportWorkLimit;
    private readonly Lock _gate = new();
    private int _version;
    private long _unpinnedBytes;
    private readonly Dictionary<(string Specifier, string? From), LinkedListNode<PathLookup>> _paths = [];
    private readonly LinkedList<PathLookup> _pathOrder = new();
    private readonly Dictionary<string, LinkedListNode<ParsedFile>> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<ParsedFile> _entryOrder = new();
    private readonly Dictionary<string, WorkingSet> _workingSets = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _workingOrder = new();

    /// <summary>
    /// Gets a stamp that changes whenever the cache is cleared.
    /// </summary>
    public int Version
    {
        get
        {
            lock (_gate)
            {
                return _version;
            }
        }
    }

    /// <summary>
    /// Gets a previously resolved path for <paramref name="specifier"/> loaded from <paramref name="fromPath"/>.
    /// </summary>
    public bool TryPath(string specifier, string? fromPath, out string? path)
    {
        lock (_gate)
        {
            var key = (specifier, fromPath);
            if (!_paths.TryGetValue(key, out var node))
            {
                path = null;
                return false;
            }

            path = node.Value.Path;
            Promote(node);
            return true;
        }
    }

    /// <summary>
    /// Stores the resolved path, or null when the specifier did not load.
    /// </summary>
    public void SetPath(string specifier, string? fromPath, string? path, int version)
    {
        lock (_gate)
        {
            if (version != _version)
            {
                return;
            }

            var key = (specifier, fromPath);
            if (_paths.TryGetValue(key, out var node))
            {
                node.Value = new(key, path);
                Promote(node);
            }
            else
            {
                _paths.Add(key, _pathOrder.AddFirst(new PathLookup(key, path)));
            }

            EvictPaths();
        }
    }

    /// <summary>
    /// Gets cached declarations and import statements for a resolved include path.
    /// </summary>
    public bool TryEntry(string path, out TEntry entry)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(path, out var node))
            {
                entry = null!;
                return false;
            }

            entry = node.Value.Entry;
            Promote(node);
            return true;
        }
    }

    /// <summary>
    /// Stores declarations and import statements for a resolved include path.
    /// </summary>
    public void SetEntry(string path, TEntry entry, int version)
    {
        lock (_gate)
        {
            if (version != _version)
            {
                return;
            }

            var bytes = entry.Bytes;
            if (bytes > EntryByteLimit)
            {
                return;
            }

            if (_entries.TryGetValue(path, out var node))
            {
                ReplaceEntry(node, entry);
                Promote(node);
            }
            else
            {
                _entries.Add(path, _entryOrder.AddFirst(new ParsedFile(path, entry)));
                _unpinnedBytes += bytes;
            }

            EvictEntries();
        }
    }

    /// <summary>
    /// Pins <paramref name="entries"/> and path keys for <paramref name="documentPath"/> so a later
    /// bind of that document does not cascade-reread after LRU eviction.
    /// Restores any working-set rows the LRU dropped during the bind.
    /// </summary>
    public void Retain(string? documentPath, IReadOnlyDictionary<string, TEntry> entries,
        IReadOnlyDictionary<(string Specifier, string? From), string?> paths, int version)
    {
        lock (_gate)
        {
            if (version != _version)
            {
                return;
            }

            var key = documentPath ?? "";
            if (_workingSets.TryGetValue(key, out var previous))
            {
                if (previous.Entries.SetEquals(entries.Keys) && previous.Paths.SetEquals(paths.Keys))
                {
                    Touch(key, _workingOrder);
                    return;
                }
            }
            else if (entries.Count == 0 && paths.Count == 0)
            {
                return;
            }

            var stored = new HashSet<string>(StringComparer.Ordinal);
            var pinned = 0L;
            foreach (var pair in entries)
            {
                var bytes = pair.Value.Bytes;
                if (bytes > EntryByteLimit || pinned + bytes > PinByteLimit)
                {
                    continue;
                }

                pinned += bytes;
                stored.Add(pair.Key);
                if (_entries.TryGetValue(pair.Key, out var node))
                {
                    ReplaceEntry(node, pair.Value);
                }
                else
                {
                    _entries.Add(pair.Key, new(new ParsedFile(pair.Key, pair.Value)));
                }
            }

            _workingSets[key] = new WorkingSet(stored, [..paths.Keys]);
            Touch(key, _workingOrder);
            while (_workingSets.Count > WorkingSetLimit && _workingOrder.Last != null)
            {
                var last = _workingOrder.Last.Value;
                _workingOrder.RemoveLast();
                _workingSets.Remove(last);
            }

            foreach (var pair in paths)
            {
                var lookup = new PathLookup(pair.Key, pair.Value);
                if (_paths.TryGetValue(pair.Key, out var node))
                {
                    node.Value = lookup;
                }
                else
                {
                    _paths.Add(pair.Key, new(lookup));
                }
            }

            RebuildPins();
            EvictEntries();
            EvictPaths();
        }
    }

    /// <summary>
    /// Drops the working set for <paramref name="documentPath"/> so its imports can age out.
    /// </summary>
    public void Release(string? documentPath)
    {
        lock (_gate)
        {
            var key = documentPath ?? "";
            if (!_workingSets.Remove(key))
            {
                return;
            }

            var node = _workingOrder.Find(key);
            if (node != null)
            {
                _workingOrder.Remove(node);
            }

            RebuildPins();
            EvictEntries();
            EvictPaths();
        }
    }

    /// <summary>
    /// Drops every remembered include.
    /// </summary>
    public void Clear()
    {
        lock (_gate)
        {
            _version++;
            _paths.Clear();
            _pathOrder.Clear();
            _entries.Clear();
            _entryOrder.Clear();
            _unpinnedBytes = 0;
            _workingSets.Clear();
            _workingOrder.Clear();
        }
    }

    // Moves a cached value to the front only while it participates in eviction.
    private static void Promote<T>(LinkedListNode<T> node)
    {
        if (node.List is { } order)
        {
            order.Remove(node);
            order.AddFirst(node);
        }
    }

    private static void Touch(string key, LinkedList<string> order)
    {
        var node = order.Find(key);
        if (node != null)
        {
            order.Remove(node);
            order.AddFirst(node);
            return;
        }

        order.AddFirst(key);
    }

    // An entry contributes to the byte total only while its node is in the eviction list.
    private void ReplaceEntry(LinkedListNode<ParsedFile> node, TEntry entry)
    {
        if (node.List != null)
        {
            _unpinnedBytes += entry.Bytes - node.Value.Entry.Bytes;
        }

        node.Value = node.Value with { Entry = entry };
    }

    // Detaches pinned nodes without dropping their cached values.
    private void RebuildPins()
    {
        var pinnedEntries = new HashSet<string>(StringComparer.Ordinal);
        var pinnedPaths = new HashSet<(string Specifier, string? From)>();
        foreach (var set in _workingSets.Values)
        {
            pinnedEntries.UnionWith(set.Entries);
            pinnedPaths.UnionWith(set.Paths);
        }

        foreach (var node in _entries.Values)
        {
            if (pinnedEntries.Contains(node.Value.Path))
            {
                if (node.List != null)
                {
                    _entryOrder.Remove(node);
                    _unpinnedBytes -= node.Value.Entry.Bytes;
                }
            }
            else if (node.List == null)
            {
                _entryOrder.AddFirst(node);
                _unpinnedBytes += node.Value.Entry.Bytes;
            }
        }

        foreach (var node in _paths.Values)
        {
            if (pinnedPaths.Contains(node.Value.Key))
            {
                node.List?.Remove(node);
            }
            else if (node.List == null)
            {
                _pathOrder.AddFirst(node);
            }
        }
    }

    // Evicts least-recently used entries until the unpinned byte budget is met.
    private void EvictEntries()
    {
        while (_unpinnedBytes > EntryByteLimit && _entryOrder.Last is { } oldest)
        {
            _entries.Remove(oldest.Value.Path);
            _entryOrder.RemoveLast();
            _unpinnedBytes -= oldest.Value.Entry.Bytes;
        }
    }

    // Evicts the oldest unpinned resolutions, including negative lookups.
    private void EvictPaths()
    {
        while (_paths.Count > pathLimit && _pathOrder.Last is { } oldest)
        {
            _paths.Remove(oldest.Value.Key);
            _pathOrder.RemoveLast();
        }
    }

    private readonly record struct PathLookup((string Specifier, string? From) Key, string? Path);

    private readonly record struct ParsedFile(string Path, TEntry Entry);

    private record WorkingSet(
        HashSet<string> Entries,
        HashSet<(string Specifier, string? From)> Paths);
}
