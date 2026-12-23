using System.Runtime.CompilerServices;

namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Names and extra symbols collected from one buffer snapshot.
/// </summary>
internal class DocumentBindings
{
    private const int ViewLimit = 4;
    private readonly Lock _viewsGate = new();
    private List<(int Caret, DocumentBindings View)>? _views;
    private IReadOnlyDictionary<string, TypeRef>? _names;
    private IReadOnlyList<Symbol>? _symbols;
    private long? _baseBytes;
    private IIncludeWorkingSet? _includes;

    /// <summary>
    /// Gets assigned names and their inferred types.
    /// </summary>
    public IReadOnlyDictionary<string, TypeRef> Names
    {
        get => _names ?? LazyInitializer.EnsureInitialized(ref _names, () =>
            Visibility?.CollectNames() ?? new Dictionary<string, TypeRef>(StringComparer.Ordinal));
        init => _names = value;
    }

    /// <summary>
    /// Gets functions declared in the buffer.
    /// </summary>
    public IReadOnlyList<Symbol> BufferSymbols
    {
        get => _symbols ?? LazyInitializer.EnsureInitialized(ref _symbols, () => Visibility?.CollectSymbols() ?? []);
        init => _symbols = value;
    }

    /// <summary>
    /// Provides point lookup without materializing a view of every visible name.
    /// </summary>
    internal BindingVisibility? Visibility { get; init; }

    /// <summary>
    /// Looks up a single visible value.
    /// </summary>
    internal bool TryName(string name, out TypeRef type) =>
        Visibility != null ? Visibility.TryName(name, out type) : Names.TryGetValue(name, out type);

    /// <summary>
    /// Looks up a single declaration name.
    /// </summary>
    internal IEnumerable<Symbol> SymbolsNamed(string name) =>
        Visibility?.SymbolsNamed(name) ?? BindingVisibility.Matching(BufferSymbols, name, StringComparer.Ordinal);

    /// <summary>
    /// Gets parsed functions of imported script modules, keyed by module id.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Symbol>> ScriptModules { get; init; } =
        new Dictionary<string, IReadOnlyList<Symbol>>(StringComparer.Ordinal);

    /// <summary>
    /// Gets function scopes; empty when the language has no nested locals.
    /// </summary>
    public IReadOnlyList<BindingScope> Scopes { get; init; } = [];

    /// <summary>
    /// Gets module-level name writes, or null when the language has no caret-relative names.
    /// </summary>
    internal NameHistory? History { get; init; }

    /// <summary>
    /// Gets whether the bind skipped uncached imports that a later request can retry.
    /// </summary>
    internal bool ImportReadsDeferred { get; init; }

    /// <summary>
    /// Sets the include files read by this bind.
    /// </summary>
    internal IIncludeWorkingSet? Includes { init => _includes = value; }

    /// <summary>
    /// Keeps the include files for the document. A bind that only tests an edit never calls this.
    /// </summary>
    internal void RetainIncludes(string? documentPath) =>
        Interlocked.Exchange(ref _includes, null)?.Retain(documentPath);

    /// <summary>
    /// Returns this snapshot with names as of <paramref name="caret"/>, then scopes containing it.
    /// </summary>
    public DocumentBindings At(int caret)
    {
        var replay = History?.LastOffset > caret;
        if (!replay && Scopes.Count == 0)
        {
            return this;
        }

        lock (_viewsGate)
        {
            if (_views != null)
            {
                for (var i = 0; i < _views.Count; i++)
                {
                    if (_views[i].Caret != caret)
                    {
                        continue;
                    }

                    var cached = _views[i].View;
                    if (i > 0)
                    {
                        _views.RemoveAt(i);
                        _views.Insert(0, (caret, cached));
                    }

                    return cached;
                }
            }

            var active = BindingVisibility.InnermostAt(Scopes, caret);
            if (!replay && active == null)
            {
                return this;
            }

            var view = new DocumentBindings
            {
                Visibility = new(Names, BufferSymbols, active, caret, replay ? History : null),
                ScriptModules = ScriptModules,
                Scopes = Scopes
            };
            _views ??= [];
            _views.Insert(0, (caret, view));
            if (_views.Count > ViewLimit)
            {
                _views.RemoveAt(_views.Count - 1);
            }

            return view;
        }
    }

    /// <summary>
    /// Approximate retained size of names, function lists, and cached scope views.
    /// </summary>
    internal long RetainedBytes()
    {
        lock (_viewsGate)
        {
            var bytes = BaseBytes();
            if (_views == null)
            {
                return bytes;
            }

            foreach (var (_, view) in _views)
            {
                bytes += 64;
                if (view._names is { } names)
                {
                    bytes += NamesBytes(names);
                }

                if (view._symbols is { } symbols && !ReferenceEquals(symbols, BufferSymbols))
                {
                    bytes += (long)symbols.Count * 32;
                }
            }

            return bytes;
        }
    }

    private long BaseBytes()
    {
        if (_baseBytes is { } cached)
        {
            return cached;
        }

        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var bytes = NamesBytes(Names, seen);
        bytes += HistoryBytes(History, seen);
        bytes += SymbolsBytes(BufferSymbols, seen);
        foreach (var pair in ScriptModules)
        {
            bytes += (long)pair.Key.Length * sizeof(char);
            bytes += SymbolsBytes(pair.Value, seen);
        }

        foreach (var scope in Scopes)
        {
            bytes += (long)scope.Name.Length * sizeof(char);
            bytes += NamesBytes(scope.Names, seen);
            bytes += HistoryBytes(scope.History, seen);
            bytes += SymbolsBytes(scope.Symbols, seen);
            foreach (var parameter in scope.Parameters)
            {
                bytes += (long)parameter.Length * sizeof(char);
            }
        }

        _baseBytes = bytes;
        return bytes;
    }

    // Counts each write and any declaration it superseded.
    private static long HistoryBytes(NameHistory? history, HashSet<object> seen)
    {
        var bytes = 0L;
        foreach (var (name, writes) in history?.Writes ?? new Dictionary<string, List<NameWrite>>())
        {
            bytes += (long)name.Length * sizeof(char);
            foreach (var write in writes)
            {
                bytes += Unsafe.SizeOf<NameWrite>() + TypeBytes(write.Type, seen);
                if (write.Symbol is { } symbol && seen.Add(symbol))
                {
                    bytes += SymbolBytes(symbol, seen);
                }
            }
        }

        return bytes;
    }

    // Counts names and, for the base snapshot, their captured declarations.
    private static long NamesBytes(IReadOnlyDictionary<string, TypeRef> names, HashSet<object>? seen = null)
    {
        var bytes = 0L;
        foreach (var pair in names)
        {
            bytes += (long)pair.Key.Length * sizeof(char) + TypeBytes(pair.Value, seen);
        }

        return bytes;
    }

    // Captured callables retain the symbol rather than encoding its signature in the type identifier.
    private static long TypeBytes(TypeRef type, HashSet<object>? seen)
    {
        var bytes = (long)type.Id.Length * sizeof(char);
        if (seen != null && type.Callable is { } symbol)
        {
            bytes += 24;
            if (seen.Add(symbol))
            {
                bytes += SymbolBytes(symbol, seen);
            }
        }

        return bytes;
    }

    private static long SymbolsBytes(IReadOnlyList<Symbol> symbols, HashSet<object> seen)
    {
        if (!seen.Add(symbols))
        {
            return 0;
        }

        var bytes = (long)symbols.Count * IntPtr.Size;
        foreach (var symbol in symbols)
        {
            if (!seen.Add(symbol))
            {
                continue;
            }

            bytes += SymbolBytes(symbol, seen);
        }

        return bytes;
    }

    // Counts a retained declaration and signature, including declarations superseded in the final buffer.
    private static long SymbolBytes(Symbol symbol, HashSet<object> seen)
    {
        var bytes = 32L + ((long)symbol.Name.Length + (symbol.ReturnType?.Length ?? 0)) * sizeof(char);
        if (symbol.Parameters != null && seen.Add(symbol.Parameters))
        {
            foreach (var parameter in symbol.Parameters)
            {
                bytes += (long)parameter.Length * sizeof(char);
            }
        }

        return bytes;
    }

    /// <summary>
    /// Gets whether the offset is in the header of the function called <paramref name="name"/>.
    /// </summary>
    internal bool IsFunctionName(string name, int offset, StringComparison comparison) =>
        Scopes.Any(scope => offset >= scope.Start && offset < scope.HeaderEnd && scope.Name.Equals(name, comparison));

    /// <summary>
    /// Gets whether <paramref name="caret"/> is inside a function parameter list.
    /// </summary>
    public bool InFunctionHeader(int caret)
    {
        foreach (var scope in Scopes)
        {
            if (caret < scope.Start || caret > scope.End)
            {
                continue;
            }

            if (caret >= scope.Start && caret < scope.HeaderEnd)
            {
                return true;
            }

            if (caret == scope.HeaderEnd && scope.HeaderEnd == scope.End)
            {
                return true;
            }
        }

        return false;
    }
}
