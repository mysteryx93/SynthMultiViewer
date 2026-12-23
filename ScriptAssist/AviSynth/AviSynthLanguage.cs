namespace HanumanInstitute.ScriptAssist.AviSynth;

/// <summary>
/// Catalog-driven AviSynth profile: <c>last</c>, implicit first clip, and internals.
/// </summary>
internal class AviSynthLanguage : ILanguage
{
    private readonly IIncludeSource? _read;
    /// <summary>
    /// Gets AviSynth comment and string rules.
    /// </summary>
    private static LexerOptions LexerOptions { get; } = new()
    {
        HashLineComments = true,
        SlashStarBlocks = true,
        SlashBracketBlocks = true,
        StarBracketBlocks = true,
        TripleQuotes = true,
        DoubledQuotes = true,
        BackslashLineContinuations = true
    };

    /// <summary>
    /// Creates a profile that optionally follows <c>Import</c> through <paramref name="read"/>.
    /// </summary>
    public AviSynthLanguage(IIncludeSource? read = null) => _read = read;

    /// <inheritdoc />
    public LexerOptions Lexer => LexerOptions;

    /// <inheritdoc />
    public StringComparison Comparison => StringComparison.OrdinalIgnoreCase;

    /// <inheritdoc />
    public IReadOnlyList<Symbol> Keywords { get; } =
    [
        new("function", null, SymbolKind.Keyword),
        new("return", null, SymbolKind.Keyword),
        new("global", null, SymbolKind.Keyword),
        new("true", null, SymbolKind.Keyword),
        new("false", null, SymbolKind.Keyword),
        new("last", null, SymbolKind.Keyword),
        new("try", null, SymbolKind.Keyword),
        new("catch", null, SymbolKind.Keyword),
        new("if", null, SymbolKind.Keyword),
        new("else", null, SymbolKind.Keyword)
    ];

    /// <inheritdoc />
    internal IncludeCache<AviSynthInclude> Includes { get; } = new();

    /// <inheritdoc />
    public void Invalidate() => Includes.Clear();

    /// <inheritdoc />
    public void ReleaseDocument(string? documentPath) => Includes.Release(documentPath);

    /// <inheritdoc />
    public DocumentBindings Bind(PreparedDocument document, IReadOnlyList<Symbol> catalog, CancellationToken token,
        string? documentPath = null) =>
        AviSynthBinder.Bind(document, Lexer, token, documentPath, _read, Includes);

    /// <inheritdoc />
    public string? ParameterName(string parameter) => ParameterNames.OfAviSynth(parameter);

    /// <inheritdoc />
    public IReadOnlyList<BrowseGroup> Browse(IReadOnlyList<Symbol> catalog, DocumentBindings bindings,
        CancellationToken token, string? documentPath)
    {
        var groups = new List<BrowseGroup>();
        Add("This file", bindings.BufferSymbols, BrowseGroupKind.Local);
        Add("Internal", catalog.Where(symbol => symbol.Group == "Internal"), BrowseGroupKind.Internal);
        Add("Plugin", catalog.Where(symbol => symbol.Group == "Plugin"), BrowseGroupKind.Plugin);
        Add("Autoload", catalog.Where(symbol => symbol.Group is not ("Internal" or "Plugin")), BrowseGroupKind.Module);
        return groups;

        void Add(string name, IEnumerable<Symbol> symbols, BrowseGroupKind kind)
        {
            var functions = Calls(symbols, kind == BrowseGroupKind.Local ? BrowseOrigin.Document : BrowseOrigin.Native, token);
            if (functions.Count > 0)
            {
                groups.Add(new(name, functions, Kind: kind));
            }
        }
    }

    /// <inheritdoc />
    public InsertionPlan? PlanInsert(BrowseFunction function, string text, int caret, DocumentBindings bindings,
        IReadOnlyList<Symbol> catalog, CancellationToken token, string? documentPath)
    {
        var changed = PreparedDocument.Create(text.Insert(caret, function.InsertText), Lexer, token, this);
        if (InsertedCall.Read(changed, function.InsertText, caret, this, token) is not { } callee ||
            ResolveCall(callee, bindings.At(caret), catalog) == null)
        {
            return null;
        }

        // A declaration in this file replaces the catalog function. An included copy stands in for it.
        var available = function.Origin == BrowseOrigin.Document
            ? bindings.BufferSymbols.Any(Matches)
            : catalog.Any(Matches) && !bindings.BufferSymbols.Any(symbol => symbol.Offset != null && Matches(symbol));
        return available ? InsertionPlan.Create(function, caret) : null;

        bool Matches(Symbol symbol) =>
            symbol.Kind == SymbolKind.Function && symbol.DisplayName.Equals(function.Name, Comparison);
    }

    // Lists each distinct overload once, ordered by name.
    private static List<BrowseFunction> Calls(IEnumerable<Symbol> symbols, BrowseOrigin origin, CancellationToken token)
    {
        var items = new List<BrowseFunction>();
        var seen = new HashSet<Symbol>(OverloadComparer.Instance);
        foreach (var symbol in symbols)
        {
            token.ThrowIfCancellationRequested();
            if (symbol.Kind == SymbolKind.Function && seen.Add(symbol))
            {
                items.Add(new(symbol.DisplayName, symbol.Signature, symbol.DisplayName + "()", symbol.Offset) { Origin = origin });
            }
        }

        items.Sort((left, right) => string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase));
        return items;
    }

    /// <inheritdoc />
    public TypeRef TypeOf(IReadOnlyList<PathSegment> segments, DocumentBindings bindings, IReadOnlyList<Symbol> catalog) =>
        segments.Count == 0 ? TypeRef.Root : AviSynthTypeWalker.TypeOf(segments, ValueVisibility(bindings));

    /// <inheritdoc />
    public IReadOnlyList<Symbol> Members(TypeRef type, IReadOnlyList<Symbol> catalog, DocumentBindings bindings)
    {
        if (type.IsRoot)
        {
            return Root(catalog, bindings);
        }
        if (type != AviSynthTypes.Clip)
        {
            return [];
        }

        var items = new List<Symbol>();
        var shadowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var symbol in bindings.BufferSymbols)
        {
            if (symbol.Kind != SymbolKind.Function)
            {
                continue;
            }

            shadowed.Add(symbol.Name);
            if (AviSynthTypes.AcceptsClip(symbol))
            {
                items.Add(symbol);
            }
        }

        foreach (var symbol in catalog)
        {
            if (symbol.Kind != SymbolKind.Function || shadowed.Contains(symbol.Name))
            {
                continue;
            }

            if (AviSynthTypes.AcceptsClip(symbol))
            {
                items.Add(symbol);
            }
        }

        return items;
    }

    /// <inheritdoc />
    public CallResolution? ResolveCall(IReadOnlyList<PathSegment> callee, DocumentBindings bindings, IReadOnlyList<Symbol> catalog)
    {
        if (callee.Count == 0) { return null; }

        var name = callee[^1].Name;
        var implicitClip = callee.Count > 1;
        if (implicitClip && !ReceiverTakesMembers(Prefix(callee), bindings))
        {
            return null;
        }

        var matches = new List<Symbol>();
        foreach (var symbol in VisibleFunctions(name, bindings, catalog))
        {
            if ((!implicitClip || AviSynthTypes.AcceptsClip(symbol)) && !matches.Contains(symbol, OverloadComparer.Instance))
            {
                matches.Add(symbol);
            }
        }

        if (matches.Count == 0)
        {
            return null;
        }

        return new() { Overloads = matches, ImplicitReceiver = implicitClip };
    }

    // Keeps matching local overloads ahead of a native or autoload function with the same name.
    private IEnumerable<Symbol> VisibleFunctions(string name, DocumentBindings bindings, IReadOnlyList<Symbol> catalog)
    {
        var shadowed = false;
        foreach (var symbol in bindings.BufferSymbols)
        {
            if (symbol.Kind == SymbolKind.Function && symbol.Name.Equals(name, Comparison))
            {
                shadowed = true;
                yield return symbol;
            }
        }

        if (!shadowed)
        {
            foreach (var symbol in catalog)
            {
                if (symbol.Kind == SymbolKind.Function && symbol.Name.Equals(name, Comparison))
                {
                    yield return symbol;
                }
            }
        }
    }

    /// <inheritdoc />
    public bool OmitsFirstClip(CallResolution resolved, Symbol overload, string firstArgument,
        DocumentBindings bindings, CancellationToken token)
    {
        if (resolved.ImplicitReceiver)
        {
            return true;
        }

        return AviSynthTypes.TakesClip(overload) && !SuppliesClip(firstArgument, bindings, token);
    }

    // Checks whether a positional argument already supplies the clip.
    private static bool SuppliesClip(string argument, DocumentBindings bindings, CancellationToken token)
    {
        if (!argument.HasText() || ExpressionParts.AssignmentEquals(argument, 0, argument.Length, stringEscapes: false) > 0)
        {
            return false;
        }

        var type = AviSynthBinder.Infer(argument, ValueVisibility(bindings), token);
        return type == AviSynthTypes.Clip || type.IsUnknown;
    }

    // Reuses the caret's scope lookup or reads names directly from a module-level binding.
    private static BindingVisibility ValueVisibility(DocumentBindings bindings) =>
        bindings.Visibility ?? new(bindings.Names, []);

    private class OverloadComparer : IEqualityComparer<Symbol>
    {
        public static OverloadComparer Instance { get; } = new();

        public bool Equals(Symbol? left, Symbol? right) =>
            ReferenceEquals(left, right) ||
            left != null && right != null && left.ImplicitLast == right.ImplicitLast &&
            StringComparer.OrdinalIgnoreCase.Equals(left.Name, right.Name) &&
            (ReferenceEquals(left.Parameters, right.Parameters) ||
                left.Parameters != null && right.Parameters != null &&
                left.Parameters.SequenceEqual(right.Parameters, StringComparer.OrdinalIgnoreCase));

        public int GetHashCode(Symbol symbol)
        {
            var hash = new HashCode();
            hash.Add(symbol.Name, StringComparer.OrdinalIgnoreCase);
            hash.Add(symbol.ImplicitLast);
            hash.Add(symbol.Parameters?.Length ?? -1);
            if (symbol.Parameters != null)
            {
                foreach (var parameter in symbol.Parameters)
                {
                    hash.Add(parameter, StringComparer.OrdinalIgnoreCase);
                }
            }

            return hash.ToHashCode();
        }
    }

    /// <inheritdoc />
    public HoverInfo? Hover(string code, CaretPath path, DocumentBindings bindings, IReadOnlyList<Symbol> catalog,
        CallWalk call)
    {
        if (path.Start >= path.End || path.End > code.Length)
        {
            return null;
        }

        var name = code[path.Start..path.End];
        if (name.Length == 0)
        {
            return null;
        }

        if (NamedArgumentHover.TryGet(code, path, name, out var parameter, call))
        {
            return parameter == null ? null : TypeHover(name, path, ParameterNames.AviSynthType(parameter));
        }

        if (path.Segments.Count > 0 && !ReceiverTakesMembers(path.Segments, bindings))
        {
            return null;
        }

        if (bindings.InFunctionHeader(path.Start) && !bindings.IsFunctionName(name, path.Start, Comparison))
        {
            return null;
        }

        if (path.Segments.Count == 0 && !Invoked(code, path.End) &&
            bindings.Names.TryGetValue(name, out var local) && !local.IsUnknown)
        {
            return TypeHover(name, path, local.Id);
        }

        foreach (var symbol in VisibleFunctions(name, bindings, catalog))
        {
            if (path.Segments.Count == 0 || AviSynthTypes.AcceptsClip(symbol))
            {
                return TypeHover(name, path, symbol.Tip);
            }
        }

        if (path.Segments.Count == 0 && bindings.Names.TryGetValue(name, out var typed) && !typed.IsUnknown)
        {
            return TypeHover(name, path, typed.Id);
        }
        return null;
    }

    private HoverInfo? TypeHover(string name, CaretPath path, string? type) =>
        NamedArgumentHover.TypeHover(name, path, type, Comparison);

    // Checks the type of a nonempty receiver path.
    private static bool ReceiverTakesMembers(IReadOnlyList<PathSegment> receiver, DocumentBindings bindings) =>
        AviSynthTypeWalker.TypeOf(receiver, ValueVisibility(bindings)) == AviSynthTypes.Clip;

    private static IReadOnlyList<PathSegment> Prefix(IReadOnlyList<PathSegment> callee)
    {
        var prefix = new PathSegment[callee.Count - 1];
        for (var i = 0; i < prefix.Length; i++)
        {
            prefix[i] = callee[i];
        }

        return prefix;
    }

    private static bool Invoked(string code, int end)
    {
        var i = end;
        while (i < code.Length && code[i] is ' ' or '\t')
        {
            i++;
        }

        return i < code.Length && code[i] == '(';
    }

    private List<Symbol> Root(IReadOnlyList<Symbol> catalog, DocumentBindings bindings)
    {
        var items = new List<Symbol>(Keywords.Count + catalog.Count + bindings.Names.Count +
            bindings.BufferSymbols.Count);
        items.AddRange(Keywords);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var symbol in bindings.BufferSymbols)
        {
            if (bindings.Names.ContainsKey(symbol.Name) || !seen.Add(symbol.Name))
            {
                continue;
            }

            items.Add(symbol);
        }

        foreach (var symbol in catalog)
        {
            if (bindings.Names.ContainsKey(symbol.Name) || !seen.Add(symbol.Name))
            {
                continue;
            }

            items.Add(symbol);
        }

        foreach (var pair in bindings.Names)
        {
            items.Add(new(pair.Key, null, SymbolKind.Local, ReturnType: pair.Value.Id));
        }

        return items;
    }
}
