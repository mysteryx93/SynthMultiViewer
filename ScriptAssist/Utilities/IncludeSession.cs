namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Resolves and parses files for one bind, independently of shared cache eviction.
/// </summary>
internal class IncludeSession<TEntry>(IncludeCache<TEntry>? cache, IIncludeSource? source, LexerOptions lexer,
    CancellationToken token, int lookupLimit = IncludeCache<TEntry>.ImportWorkLimit,
    int readFileLimit = IncludeCache<TEntry>.ImportWorkLimit) : IIncludeWorkingSet
    where TEntry : IncludeEntry, IIncludeParse<TEntry>
{
    private readonly int _version = cache?.Version ?? 0;
    private readonly Dictionary<string, TEntry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Specifier, string? From), string?> _paths = [];
    private int _reads;
    private int _readFiles;
    private int _depth;

    /// <summary>
    /// Gets the token for this traversal's parsing and execution.
    /// </summary>
    public CancellationToken Token => token;

    /// <summary>
    /// Gets whether an uncached lookup was skipped and a warmer traversal could find more files.
    /// </summary>
    public bool ReadLimitReached { get; private set; }

    /// <summary>
    /// Resolves one edge and supplies the file-local parse, reusing it for all aliases of the resolved path.
    /// </summary>
    public bool TryResolve(string specifier, string? fromPath, out string path, out TEntry entry)
    {
        token.ThrowIfCancellationRequested();
        path = null!;
        entry = null!;
        if (source == null)
        {
            return false;
        }

        var key = (specifier, fromPath);
        if (_paths.TryGetValue(key, out var resolved) || cache?.TryPath(specifier, fromPath, out resolved) == true)
        {
            _paths[key] = resolved;
            if (resolved == null)
            {
                return false;
            }

            if (TryEntry(resolved, out entry))
            {
                path = resolved;
                return true;
            }
        }

        if (_entries.Count >= IncludeCache<TEntry>.ImportGraphLimit)
        {
            return false;
        }

        if (_reads >= lookupLimit || _readFiles >= readFileLimit)
        {
            ReadLimitReached = true;
            return false;
        }

        _reads++;
        var file = source.Read(specifier, fromPath);
        token.ThrowIfCancellationRequested();
        _paths[key] = file?.Path;
        cache?.SetPath(specifier, fromPath, file?.Path, _version);
        if (!file.HasValue)
        {
            return false;
        }

        path = file.Value.Path;
        if (TryEntry(path, out entry))
        {
            return true;
        }

        _readFiles++;
        entry = TEntry.Parse(file.Value.Text, lexer, token);
        token.ThrowIfCancellationRequested();
        _entries[path] = entry;
        cache?.SetEntry(path, entry, _version);
        return true;
    }

    /// <inheritdoc />
    public void Retain(string? documentPath) => cache?.Retain(documentPath, _entries, _paths, _version);

    /// <summary>
    /// Reserves one level for a recursive import.
    /// </summary>
    public bool TryDepth()
    {
        if (_depth >= IncludeCache<TEntry>.ImportDepthLimit)
        {
            return false;
        }

        _depth++;
        return true;
    }

    /// <summary>
    /// Releases the current recursion level.
    /// </summary>
    public void LeaveDepth() => _depth--;

    // Shares parsed files within the traversal even if the shared copy ages out.
    private bool TryEntry(string path, out TEntry entry)
    {
        if (_entries.TryGetValue(path, out entry!))
        {
            return true;
        }

        if (_entries.Count < IncludeCache<TEntry>.ImportGraphLimit && cache?.TryEntry(path, out entry) == true)
        {
            _entries[path] = entry;
            return true;
        }

        return false;
    }
}
