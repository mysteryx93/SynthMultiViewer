namespace HanumanInstitute.ScriptAssist.VapourSynth;

/// <summary>
/// Owns the names, declarations, and history of one document or imported module while it executes.
/// </summary>
internal class VapourSynthBindingState(VapourSynthModuleGraph graph, string? documentPath,
    VapourSynthCatalogIndex index, CancellationToken token, Dictionary<string, TypeRef> names, SymbolList symbols,
    IReadOnlyList<BindingScope>? scopes = null, NameHistory? history = null)
{
    private BindingScope? _scope;
    private DocumentBindings? _environment;
    private int _offset = -1;

    /// <summary>
    /// Gets the import graph shared by the traversal.
    /// </summary>
    public VapourSynthModuleGraph Graph => graph;

    /// <summary>
    /// Gets the path that relative imports start from.
    /// </summary>
    public string? DocumentPath => documentPath;

    /// <summary>
    /// Gets whether module aliases are browseable declarations: in imported modules and function scopes.
    /// </summary>
    public bool ExportsAliases => history == null || _scope != null;

    /// <summary>
    /// Gets the latest values in the current scope.
    /// </summary>
    public Dictionary<string, TypeRef> Names => _scope == null ? names : (Dictionary<string, TypeRef>)_scope.Names;

    /// <summary>
    /// Gets the latest declarations in the current scope.
    /// </summary>
    public SymbolList Symbols => _scope == null ? symbols : (SymbolList)_scope.Symbols;

    /// <summary>
    /// Gets the values visible to an expression at the current offset. A function body is bound after the whole
    /// module, so it reads module names from their history, as a caret query does.
    /// </summary>
    public DocumentBindings Environment => _environment ??= new()
    {
        Visibility = _scope == null ? new(names, symbols) : new(names, symbols, _scope, _offset, history),
        ScriptModules = graph.Modules,
        Scopes = scopes ?? []
    };

    /// <summary>
    /// Selects the scope and source offset that the following writes belong to.
    /// </summary>
    public void Enter(BindingScope? scope, int offset)
    {
        if (!ReferenceEquals(_scope, scope) || scope != null && _offset != offset)
        {
            _environment = null;
        }

        _scope = scope;
        _offset = offset;
    }

    /// <summary>
    /// Replaces the value and declaration of one name and records the write for caret queries.
    /// </summary>
    public void Write(string name, TypeRef? value, Symbol? symbol = null) => Write(value, symbol, name, _offset, null);

    /// <summary>
    /// Assigns a value that takes effect after the statement, so its right-hand side still reads the previous one.
    /// </summary>
    public void Assign(string name, TypeRef value, Range target, int statementEnd) =>
        Write(value, null, name, statementEnd + 1, (target.Start.Value, target.End.Value));

    private void Write(TypeRef? value, Symbol? symbol, string name, int effective, (int Start, int End)? target)
    {
        if (value.HasValue)
        {
            Names[name] = value.Value;
        }
        else
        {
            Names.Remove(name);
        }

        if (symbol != null)
        {
            Symbols.Replace(symbol);
        }
        else
        {
            Symbols.Remove(name);
        }

        (_scope == null ? history : _scope.History)?.Record(name,
            new(effective, value.GetValueOrDefault(), Remove: !value.HasValue, symbol, target));
    }

    /// <summary>
    /// Clears a name that the document rebinds to something unresolved, so an earlier value is not kept.
    /// </summary>
    public void Forget(string name)
    {
        if (Environment.TryName(name, out _) || Environment.SymbolsNamed(name).Any())
        {
            Write(name, TypeRef.Unknown);
        }
    }

    /// <summary>
    /// Types an expression in the current scope; <paramref name="decided"/> reports a form that cannot keep
    /// the previous value of its target.
    /// </summary>
    public TypeRef Infer(string expression, out bool decided)
    {
        var type = VapourSynthTypeWalker.Infer(expression, Environment, index, token, out decided);
        return type.IsRoot ? TypeRef.Unknown : type;
    }

    /// <summary>
    /// Publishes the final bindings without retaining the mutable symbol indexes.
    /// </summary>
    public DocumentBindings Freeze(IncludeSession<VapourSynthModuleParse> includes)
    {
        foreach (var scope in scopes ?? [])
        {
            scope.Symbols = ((SymbolList)scope.Symbols).Freeze();
        }

        graph.Freeze();
        names.Remove("");
        return new()
        {
            Names = names,
            ScriptModules = graph.Modules,
            BufferSymbols = symbols.Freeze(),
            Scopes = scopes ?? [],
            History = history,
            ImportReadsDeferred = includes.ReadLimitReached,
            Includes = includes
        };
    }
}
