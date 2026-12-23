namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// One task per configuration, including failures. A forced refresh of the same key keeps the last
/// successful catalog when enumeration throws. Cancellation never restarts native enumeration.
/// </summary>
internal class CatalogCache(ISymbolSource source)
{
    private readonly Lock _gate = new();
    private Task<IReadOnlyList<Symbol>>? _task;
    private string? _key;
    private string? _lastKey;
    private IReadOnlyList<Symbol>? _last;

    /// <summary>
    /// Updates configuration and optionally starts enumeration.
    /// Returns whether the host changed the configured key.
    /// </summary>
    public bool Configure(string key, bool enumerate)
    {
        lock (_gate)
        {
            var changed = _key != key;
            if ((_key ?? "") != key)
            {
                _task = null;
            }

            _key = key;
            if (enumerate && _task == null)
            {
                Start(key);
            }

            return changed;
        }
    }

    /// <summary>
    /// Forces enumeration for the current configuration, including the default before configuration.
    /// </summary>
    public void Refresh()
    {
        lock (_gate)
        {
            Start(_key ?? "");
        }
    }

    /// <summary>
    /// Waits for the shared catalog without cancelling its native enumeration.
    /// </summary>
    public Task<IReadOnlyList<Symbol>> GetAsync(CancellationToken token)
    {
        lock (_gate)
        {
            return (_task ?? Start(_key ?? "")).WaitAsync(token);
        }
    }

    // Starts a worker under the cache lock and identifies the only task that may publish its result.
    private Task<IReadOnlyList<Symbol>> Start(string key)
    {
        var previous = _lastKey == key ? _last : null;
        Task<IReadOnlyList<Symbol>>? work = null;
        work = Task.Run<IReadOnlyList<Symbol>>(() =>
        {
            try
            {
                var result = source.Enumerate();
                lock (_gate)
                {
                    if (ReferenceEquals(_task, work))
                    {
                        _last = result;
                        _lastKey = key;
                    }
                }

                return result;
            }
            catch (Exception)
            {
                return previous ?? [];
            }
        });
        return _task = work;
    }
}
