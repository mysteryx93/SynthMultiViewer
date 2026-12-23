namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Resolves names from the nearest scope through the module, as of a caret or the latest write.
/// </summary>
internal class BindingVisibility(
    IReadOnlyDictionary<string, TypeRef> globals,
    IReadOnlyList<Symbol> functions,
    BindingScope? scope = null,
    int caret = int.MaxValue,
    NameHistory? history = null)
{
    private readonly IEqualityComparer<string> _comparer = globals is Dictionary<string, TypeRef> dictionary
        ? dictionary.Comparer : StringComparer.Ordinal;

    /// <summary>
    /// Finds the visible value, stopping at a declaration that shadows it.
    /// </summary>
    public bool TryName(string name, out TypeRef type)
    {
        var owner = DeclaringScope(name);
        var writes = owner == null ? history : owner.History;
        if (writes == null)
        {
            return (owner?.Names ?? globals).TryGetValue(name, out type);
        }

        var write = writes.At(name, caret);
        type = write?.Type ?? default;
        return write is { Remove: false };
    }

    /// <summary>
    /// Finds the declarations for one name, preserving overloads at the winning scope.
    /// A function body can call functions that the module defines below it, but not later imports.
    /// </summary>
    public IEnumerable<Symbol> SymbolsNamed(string name)
    {
        var owner = DeclaringScope(name);
        var writes = owner == null ? history : owner.History;
        if (writes?.At(name, caret) is { } write)
        {
            return write.Symbol is { } declaration ? [declaration] : [];
        }

        if (writes?.Contains(name) == true)
        {
            return owner == null && scope != null && writes.LastDefinition(name) is { } definition ? [definition] : [];
        }

        return Matching(owner?.Symbols ?? functions, name, _comparer);
    }

    /// <summary>
    /// Collects visible values for a consumer that enumerates names.
    /// </summary>
    public IReadOnlyDictionary<string, TypeRef> CollectNames()
    {
        var names = new Dictionary<string, TypeRef>(globals.Count, _comparer);
        Add(history?.Writes.Keys ?? globals.Keys);
        for (var active = scope; active != null; active = active.Enclosing)
        {
            Add(active.History?.Writes.Keys ?? active.Names.Keys);
        }

        return names;

        void Add(IEnumerable<string> keys)
        {
            foreach (var name in keys)
            {
                if (name.Length > 0 && TryName(name, out var type))
                {
                    names.TryAdd(name, type);
                }
            }
        }
    }

    /// <summary>
    /// Collects visible declarations for a consumer that enumerates symbols.
    /// </summary>
    public IReadOnlyList<Symbol> CollectSymbols()
    {
        if (history == null && scope == null)
        {
            return functions;
        }

        var visible = new List<Symbol>();
        if (history == null)
        {
            visible.AddRange(functions.Where(symbol => DeclaringScope(symbol.Name) == null));
        }
        else
        {
            foreach (var name in history.Writes.Keys)
            {
                if (DeclaringScope(name) == null)
                {
                    visible.AddRange(SymbolsNamed(name));
                }
            }
        }

        for (var active = scope; active != null; active = active.Enclosing)
        {
            foreach (var name in active.History?.Writes.Keys ?? [])
            {
                if (ReferenceEquals(active, DeclaringScope(name)))
                {
                    visible.AddRange(SymbolsNamed(name));
                }
            }
        }

        return visible;
    }

    // Finds the nearest scope which owns a name, whether it is a value or declaration.
    private BindingScope? DeclaringScope(string name)
    {
        var owner = scope;
        while (owner != null && !(owner.History?.Contains(name) ?? owner.Names.ContainsKey(name)))
        {
            owner = owner.Enclosing;
        }

        return owner;
    }

    /// <summary>
    /// Selects the innermost scope containing the caret.
    /// </summary>
    internal static BindingScope? InnermostAt(IReadOnlyList<BindingScope> scopes, int caret)
    {
        for (var i = scopes.Count - 1; i >= 0; i--)
        {
            if (caret >= scopes[i].Start && caret <= scopes[i].End)
            {
                return scopes[i];
            }
        }

        return null;
    }

    /// <summary>
    /// Enumerates only symbols with the requested name.
    /// </summary>
    internal static IEnumerable<Symbol> Matching(IReadOnlyList<Symbol> symbols, string name,
        IEqualityComparer<string> comparer) =>
        symbols is SymbolList indexed && comparer == StringComparer.Ordinal
            ? indexed.TryGet(name, out var found) ? [found] : []
            : symbols.Where(symbol => comparer.Equals(symbol.Name, name));
}
