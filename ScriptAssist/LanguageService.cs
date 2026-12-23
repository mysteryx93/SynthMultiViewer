using System.Runtime.CompilerServices;

namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Combines a cached catalog with a language profile and a document snapshot cache.
/// </summary>
internal class LanguageService : ILanguageService
{
    private readonly ILanguage _language;
    private readonly CatalogCache _catalog;
    private readonly Lock _cacheGate = new();
    private readonly List<DocumentSnapshot> _snapshots = [];
    private readonly Dictionary<SnapshotKey, InflightBuild> _inflight = [];
    private int _generation;
    private CancellationTokenSource _catalogLifetime = new();
    internal const int SnapshotLimit = 8;
    internal const int InsertionBindLimit = 4;
    private const long SnapshotByteLimit = 16 * 1024 * 1024;

    /// <summary>
    /// Creates a service for <paramref name="language"/> using <paramref name="catalog"/>.
    /// </summary>
    public LanguageService(ILanguage language, CatalogCache catalog)
    {
        _language = language.CheckNotNull();
        _catalog = catalog.CheckNotNull();
    }

    /// <inheritdoc />
    public async Task<Reply> GetAsync(string text, int caret, CancellationToken cancellationToken,
        string? documentPath = null, bool completions = true)
    {
        if (caret < 0 || caret > text.Length)
        {
            return new([], null);
        }

        var snapshot = await CurrentSnapshotAsync(text, cancellationToken, documentPath).ConfigureAwait(false);
        return await ReplyAsync(snapshot, caret, cancellationToken, completions).ConfigureAwait(false);
    }

    /// <summary>
    /// Computes completion, call insight, and hover from a shared document snapshot.
    /// </summary>
    internal async Task<Reply> AnalyzeAsync(string text, int caret, IReadOnlyList<Symbol> native,
        CancellationToken token = default, string? documentPath = null, bool completions = true)
    {
        if (caret < 0 || caret > text.Length)
        {
            return new([], null);
        }

        var snapshot = await SnapshotAsync(text, native, token, documentPath).ConfigureAwait(false);
        return await ReplyAsync(snapshot, caret, token, completions).ConfigureAwait(false);
    }

    private Task<Reply> ReplyAsync(DocumentSnapshot snapshot, int caret, CancellationToken token, bool completions) =>
        Task.Run(() => ReplyFrom(snapshot, caret, token, completions), token);

    private Reply ReplyFrom(DocumentSnapshot snapshot, int caret, CancellationToken token, bool completions)
    {
        if (snapshot.Masked.IsLiteral(caret))
        {
            return new([], null);
        }

        token.ThrowIfCancellationRequested();
        var bindings = snapshot.Bindings.At(caret);
        var path = ExpressionReader.Read(snapshot.Masked.Code, caret, _language, token, snapshot.Joins);
        var walk = CallScanner.Walk(snapshot.Masked.Code, _language, bindings, snapshot.Catalog, token,
            snapshot.Quoted, caret, snapshot.Joins);
        if (bindings.InFunctionHeader(caret))
        {
            walk = walk with { Scan = null };
        }

        var scan = walk.Scan;
        var insight = scan?.Insight;
        List<CompletionItem>? items = null;
        if (completions)
        {
            var openIndex = walk.Unclosed == '[' && path.Segments.Count == 0 && path.Typed.Length == 0;
            items = openIndex ? [] : Complete(path, snapshot, bindings, token);
            AddParameterNames(items, path, scan, snapshot.Masked.Code);
        }

        var hover = _language.Hover(snapshot.Masked.Code, path, bindings, snapshot.Catalog, walk);
        if (items == null)
        {
            return new([], insight, hover);
        }

        var comparison = _language.Comparison;
        var comparer = comparison == StringComparison.OrdinalIgnoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        return new(items.OrderByDescending(x => x.Priority).ThenBy(x => x.InsertionText, comparer)
            .DistinctBy(x => x.InsertionText, comparer).ToArray(), insight, hover);
    }

    // Resolves a receiver only when the request needs ordinary completion items.
    private List<CompletionItem> Complete(CaretPath path, DocumentSnapshot snapshot,
        DocumentBindings bindings, CancellationToken token)
    {
        var receiver = _language.TypeOf(path.Segments, bindings, snapshot.Catalog);
        var members = _language.Members(receiver, snapshot.Catalog, bindings);
        var comparison = _language.Comparison;
        var items = new List<CompletionItem>();
        foreach (var symbol in members)
        {
            token.ThrowIfCancellationRequested();
            var name = symbol.DisplayName;
            if (name.Length == 0 || !name.StartsWith(path.Typed, comparison))
            {
                continue;
            }

            items.Add(new(name, path.Start, path.End - path.Start, symbol.Kind, symbol.Signature));
        }
        return items;
    }

    private static string ParameterInsertion(string name, string code, int end)
    {
        var i = end;
        while (i < code.Length && char.IsWhiteSpace(code[i]))
        {
            i++;
        }

        return i < code.Length && code[i] == '=' ? name : name + "=";
    }

    /// <summary>
    /// Builds explorer groups from the catalog and the snapshot shared with completion.
    /// </summary>
    public async Task<IReadOnlyList<BrowseGroup>> BrowseAsync(string text, CancellationToken cancellationToken,
        string? documentPath = null)
    {
        var snapshot = await CurrentSnapshotAsync(text, cancellationToken, documentPath).ConfigureAwait(false);
        return await Task.Run(() => _language.Browse(snapshot.Catalog, snapshot.Bindings, cancellationToken, documentPath),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Plans how an explorer function is written into the document, or returns null when it cannot be called there.
    /// Replacing the catalog cancels a pending plan and marks a finished one as invalidated.
    /// </summary>
    public async Task<InsertionPlan?> PlanInsertAsync(BrowseFunction function, string text, int caret,
        CancellationToken cancellationToken, string? documentPath = null)
    {
        function.CheckNotNull();
        caret.CheckRange(min: 0, max: text.Length);
        var invalidated = Volatile.Read(ref _catalogLifetime).Token;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, invalidated);
        var token = linked.Token;
        var snapshot = await CurrentSnapshotAsync(text, token, documentPath).ConfigureAwait(false);
        // Every attempt reads more of the imports that the previous one deferred.
        for (var attempt = 1; snapshot.Bindings.ImportReadsDeferred && attempt < InsertionBindLimit; attempt++)
        {
            snapshot = await CurrentSnapshotAsync(text, token, documentPath).ConfigureAwait(false);
        }

        var plan = await Task.Run(() => _language.PlanInsert(function, text, caret, snapshot.Bindings, snapshot.Catalog,
            token, documentPath), token).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        // The linked token is cancelled later, from a callback on another thread.
        invalidated.ThrowIfCancellationRequested();
        return plan == null ? null : plan with { Invalidated = invalidated };
    }

    /// <summary>
    /// Drops cached document analysis so the next request rebinds includes and assignments.
    /// </summary>
    public void Invalidate()
    {
        lock (_cacheGate)
        {
            _generation++;
            _ = _catalogLifetime.CancelAsync();
            _catalogLifetime = new();
            _snapshots.Clear();
            foreach (var build in _inflight.Values)
            {
                build.Retire(cancel: true);
            }

            _inflight.Clear();
            _language.Invalidate();
        }
    }

    private void AddParameterNames(List<CompletionItem> items, CaretPath path, CallScan? scan, string code)
    {
        if (scan == null || path.Segments.Count > 0 || scan.InNestedDelimiter ||
            !ParameterNames.AtArgumentStart(scan.CurrentArgument))
        {
            return;
        }

        var seen = new HashSet<string>(_language.Comparison == StringComparison.OrdinalIgnoreCase
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);
        foreach (var arguments in scan.Arguments)
        {
            foreach (var parameter in arguments.AvailableKeywords())
            {
                var name = parameter.Name!;
                if (seen.Add(name) && name.StartsWith(path.Typed, _language.Comparison))
                {
                    items.Add(new(ParameterInsertion(name, code, path.End), path.Start, path.End - path.Start,
                        SymbolKind.Keyword, parameter.Text, 2));
                }
            }
        }
    }

    // Waits for the catalog again when a refresh replaced it, so a slow enumeration cannot supply the reply.
    private async Task<DocumentSnapshot> CurrentSnapshotAsync(string text, CancellationToken token, string? documentPath)
    {
        while (true)
        {
            var generation = Volatile.Read(ref _generation);
            var native = await _catalog.GetAsync(token).ConfigureAwait(false);
            if (generation == Volatile.Read(ref _generation))
            {
                return await SnapshotAsync(text, native, token, documentPath, generation).ConfigureAwait(false);
            }
        }
    }

    // Share one worker build while each caller awaits with its own cancellation token.
    private async Task<DocumentSnapshot> SnapshotAsync(string text, IReadOnlyList<Symbol> native,
        CancellationToken token, string? documentPath, int? generation = null)
    {
        token.ThrowIfCancellationRequested();
        var key = new SnapshotKey(text, documentPath, native);
        InflightBuild inflight;
        lock (_cacheGate)
        {
            if (generation.HasValue && generation != _generation)
            {
                throw new OperationCanceledException("The catalog was refreshed before the document was bound.");
            }

            for (var i = 0; i < _snapshots.Count; i++)
            {
                var item = _snapshots[i];
                if (item.Key.Equals(key))
                {
                    if (i > 0)
                    {
                        _snapshots.RemoveAt(i);
                        _snapshots.Insert(0, item);
                    }

                    return item;
                }
            }

            if (_inflight.TryGetValue(key, out inflight!))
            {
                inflight.Waiters++;
            }
            else
            {
                inflight = new InflightBuild(_generation, new CancellationTokenSource());
                inflight.Work = Task.Run(() => Build(key, inflight.Token),
                    inflight.Token);
                _inflight[key] = inflight;
            }
        }

        DocumentSnapshot? snapshot = null;
        try
        {
            snapshot = await inflight.Work.WaitAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            lock (_cacheGate)
            {
                if (_generation != inflight.Generation)
                {
                    throw new OperationCanceledException("The snapshot was invalidated while it was building.");
                }

                return snapshot;
            }
        }
        finally
        {
            lock (_cacheGate)
            {
                inflight.Waiters--;
                var abandon = inflight.Waiters == 0 && !inflight.Work.IsCompleted;
                var finished = inflight.Work.IsCompleted &&
                    (snapshot != null || inflight.Waiters == 0 || !inflight.Work.IsCompletedSuccessfully);
                if ((abandon || finished) &&
                    _inflight.TryGetValue(key, out var current) && ReferenceEquals(current, inflight))
                {
                    _inflight.Remove(key);
                    inflight.Retire(abandon);
                }

                if (snapshot is { Bindings.ImportReadsDeferred: false } &&
                    _generation == inflight.Generation && !inflight.Published)
                {
                    inflight.Published = true;
                    Publish(snapshot);
                }
            }
        }
    }

    // Prepares and binds the document described by the same key used for cache lookup.
    private DocumentSnapshot Build(SnapshotKey key, CancellationToken token)
    {
        var prepared = PreparedDocument.Create(key.Text, _language.Lexer, token, _language);
        var bindings = _language.Bind(prepared, key.Catalog, token, key.Path);
        token.ThrowIfCancellationRequested();
        bindings.RetainIncludes(key.Path);
        return new DocumentSnapshot(key, prepared.Masked, prepared.Quoted, prepared.Joins, bindings);
    }

    // Replaces the previous revision for a document and evicts the least recent snapshots.
    private void Publish(DocumentSnapshot snapshot)
    {
        _snapshots.RemoveAll(item => item.Key.SameDocument(snapshot.Key));
        _snapshots.Insert(0, snapshot);
        var total = 0L;
        foreach (var item in _snapshots)
        {
            total += item.Bytes;
        }

        while (_snapshots.Count > SnapshotLimit || total > SnapshotByteLimit && _snapshots.Count > 1)
        {
            var last = _snapshots[^1];
            total -= last.Bytes;
            _snapshots.RemoveAt(_snapshots.Count - 1);
            // Unsaved documents share a null path, so the remaining ones can still use its includes.
            if (_snapshots.All(item => item.Key.Path != last.Key.Path))
            {
                _language.ReleaseDocument(last.Key.Path);
            }
        }
    }

    private class InflightBuild(int generation, CancellationTokenSource cts)
    {
        public int Generation { get; } = generation;
        public CancellationToken Token { get; } = cts.Token;
        public int Waiters { get; set; } = 1;
        public bool Published { get; set; }
        public Task<DocumentSnapshot> Work { get; set; } = null!;

        // Signals cancellation without running language callbacks under the snapshot lock.
        public void Retire(bool cancel) =>
            _ = DisposeAsync(cancel ? cts.CancelAsync() : Task.CompletedTask);

        // Releases the token source once the worker and any cancellation callbacks have finished.
        private async Task DisposeAsync(Task cancellation)
        {
            var completion = Task.WhenAll(Work, cancellation);
            try
            {
                await completion.ConfigureAwait(false);
            }
            catch
            {
                _ = completion.Exception;
            }
            finally
            {
                cts.Dispose();
            }
        }
    }

    private readonly struct SnapshotKey(string text, string? path, IReadOnlyList<Symbol> catalog) : IEquatable<SnapshotKey>
    {
        public string Text { get; } = text;
        public string? Path { get; } = path;
        public IReadOnlyList<Symbol> Catalog { get; } = catalog;

        public bool Equals(SnapshotKey other) => Path == other.Path && ReferenceEquals(Catalog, other.Catalog) &&
            Text == other.Text;

        public override bool Equals(object? obj) => obj is SnapshotKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Text, Path, RuntimeHelpers.GetHashCode(Catalog));

        // Unsaved buffers have no path, so their text also identifies the document.
        public bool SameDocument(SnapshotKey other) => Path == other.Path && ReferenceEquals(Catalog, other.Catalog) &&
            (Path != null || Text == other.Text);
    }

    // Keeps the views that replies read. Statement spans are only needed while binding.
    private record DocumentSnapshot(SnapshotKey Key, LexedBuffer Masked, string Quoted, bool[] Joins,
        DocumentBindings Bindings)
    {
        public IReadOnlyList<Symbol> Catalog => Key.Catalog;
        public long Bytes => (long)Key.Text.Length * sizeof(char) * (ReferenceEquals(Key.Text, Quoted) ? 2 : 3) +
            Joins.Length + Bindings.RetainedBytes() + Masked.LiteralBytes;
    }
}
