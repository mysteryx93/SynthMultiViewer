using System.Collections.Immutable;

namespace HanumanInstitute.ScriptAssist.VapourSynth;

/// <summary>
/// Catalog-driven VapourSynth profile: bound plugins, vs/core/VideoNode members, same-file types.
/// </summary>
internal class VapourSynthLanguage : ILanguage
{
    private readonly IIncludeSource? _read;
    private readonly IPackageDirectory? _directory;
    private readonly InstalledPackageCache _packages = new();

    /// <summary>
    /// Gets Python-like comment and string rules.
    /// </summary>
    internal static LexerOptions LexerOptions { get; } = new()
    {
        HashLineComments = true,
        SingleQuotes = true,
        TripleQuotes = true,
        StringEscapes = true,
        PythonLineContinuations = true,
        Lambdas = true
    };

    /// <summary>
    /// Creates a profile that optionally follows Python imports through <paramref name="read"/> and lists the
    /// packages of <paramref name="directory"/> in the explorer.
    /// </summary>
    public VapourSynthLanguage(IIncludeSource? read = null, IPackageDirectory? directory = null)
    {
        _read = read;
        _directory = directory;
    }

    /// <inheritdoc />
    public LexerOptions Lexer => LexerOptions;

    /// <inheritdoc />
    public StringComparison Comparison => StringComparison.Ordinal;

    /// <inheritdoc />
    public IReadOnlyList<Symbol> Keywords { get; } =
    [
        new("import", null, SymbolKind.Keyword),
        new("from", null, SymbolKind.Keyword),
        new("as", null, SymbolKind.Keyword),
        new("def", null, SymbolKind.Keyword),
        new("return", null, SymbolKind.Keyword),
        new("if", null, SymbolKind.Keyword),
        new("else", null, SymbolKind.Keyword),
        new("elif", null, SymbolKind.Keyword),
        new("for", null, SymbolKind.Keyword),
        new("while", null, SymbolKind.Keyword),
        new("in", null, SymbolKind.Keyword),
        new("True", null, SymbolKind.Keyword),
        new("False", null, SymbolKind.Keyword),
        new("None", null, SymbolKind.Keyword),
        new("and", null, SymbolKind.Keyword),
        new("or", null, SymbolKind.Keyword),
        new("not", null, SymbolKind.Keyword),
        new("vs", null, SymbolKind.Keyword),
        new("core", null, SymbolKind.Keyword)
    ];

    // Keep a large package and neighboring package lookups warm across explorer refreshes.
    private IncludeCache<VapourSynthModuleParse> Includes { get; } = new(VapourSynthModuleGraph.PackageLookupLimit);

    /// <inheritdoc />
    public void Invalidate()
    {
        // Clearing packages last rejects any that were still loading from the previous includes.
        Includes.Clear();
        _packages.Clear();
    }

    /// <inheritdoc />
    public void ReleaseDocument(string? documentPath) => Includes.Release(documentPath);

    /// <inheritdoc />
    public DocumentBindings Bind(PreparedDocument document, IReadOnlyList<Symbol> catalog, CancellationToken token,
        string? documentPath = null) =>
        VapourSynthBinder.Bind(document, catalog, Lexer, token, documentPath, _read, Includes);

    /// <inheritdoc />
    public string? ParameterName(string parameter) => ParameterNames.OfPython(parameter);

    /// <inheritdoc />
    public IReadOnlyList<BrowseGroup> Browse(IReadOnlyList<Symbol> catalog, DocumentBindings bindings,
        CancellationToken token, string? documentPath)
    {
        var groups = new List<BrowseGroup>();
        var index = VapourSynthCatalogIndex.Build(catalog);
        foreach (var ns in index.Namespaces)
        {
            token.ThrowIfCancellationRequested();
            var functions = Calls(index.Functions(ns.Name, false), ns.Name);
            if (functions.Count > 0)
            {
                groups.Add(new(ns.Name, functions, ns.Tip, BrowseGroupKind.Plugin));
            }
        }

        var imported = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in bindings.Names)
        {
            token.ThrowIfCancellationRequested();
            if (pair.Key is "vs" or "vapoursynth")
            {
                continue;
            }

            var script = VapourSynthTypes.ScriptOf(pair.Value);
            if (script == null || !imported.Add(script))
            {
                continue;
            }

            var functions = ScriptCalls(pair.Key, script, bindings.ScriptModules, token, import: null);
            if (functions.Count > 0)
            {
                groups.Add(new(pair.Key, functions, ModuleTip(pair.Value), BrowseGroupKind.Module));
            }
        }

        AddInstalled(groups, bindings, imported, token, documentPath);
        var local = Calls(bindings.BufferSymbols, ns: null);
        if (local.Count > 0)
        {
            groups.Add(new("This file", local, Kind: BrowseGroupKind.Local));
        }

        groups.Sort(CompareGroups);
        return groups;
    }

    /// <inheritdoc />
    public InsertionPlan? PlanInsert(BrowseFunction function, string text, int caret, DocumentBindings bindings,
        IReadOnlyList<Symbol> catalog, CancellationToken token, string? documentPath)
    {
        if (LeadsTo(null))
        {
            return InsertionPlan.Create(function, caret);
        }

        // An import must not guess at unread imports or take over a name that the document uses for something else.
        if (function.Origin.Import is not { } module || bindings.ImportReadsDeferred || IsBound(module, bindings.At(caret)))
        {
            return null;
        }

        var import = VapourSynthImports.Place(text, module);
        return import.Offset <= caret && LeadsTo(import) ? InsertionPlan.Create(function, caret, import) : null;

        // Reads the call from the document as the plan would leave it, then binds that document to resolve the call.
        bool LeadsTo(TextInsertion? edit)
        {
            var offset = caret + (edit?.Text.Length ?? 0);
            var changed = text.Insert(caret, function.InsertText);
            changed = edit == null ? changed : changed.Insert(edit.Offset, edit.Text);
            var prepared = PreparedDocument.Create(changed, Lexer, token, this);
            return InsertedCall.Read(prepared, function.InsertText, offset, this, token) is { } callee &&
                Reaches(function.Origin, Resolve(callee, Bind(prepared, catalog, token, documentPath).At(offset),
                    VapourSynthCatalogIndex.Build(catalog)));
        }
    }

    // Checks that a call found the declaration of the explorer row it was written for.
    private static bool Reaches(BrowseOrigin origin, CallTarget target) => target.Declarations.Count > 0 && origin.Kind switch
    {
        BrowseOriginKind.Module => VapourSynthTypes.ScriptOf(target.Receiver) == origin.Module,
        BrowseOriginKind.Document => target.Defined,
        _ => VapourSynthTypes.NamespaceOf(target.Receiver) != null && !target.Bound
    };

    private static bool IsBound(string name, DocumentBindings bindings) =>
        bindings.TryName(name, out _) || bindings.SymbolsNamed(name).Any();

    /// <inheritdoc />
    public TypeRef TypeOf(IReadOnlyList<PathSegment> segments, DocumentBindings bindings, IReadOnlyList<Symbol> catalog) =>
        VapourSynthTypeWalker.TypeOf(segments, bindings, VapourSynthCatalogIndex.Build(catalog));

    /// <inheritdoc />
    public IReadOnlyList<Symbol> Members(TypeRef type, IReadOnlyList<Symbol> catalog, DocumentBindings bindings) =>
        VapourSynthMembers.Of(type, Keywords, bindings, VapourSynthCatalogIndex.Build(catalog));

    /// <inheritdoc />
    public CallResolution? ResolveCall(IReadOnlyList<PathSegment> callee, DocumentBindings bindings, IReadOnlyList<Symbol> catalog)
    {
        if (callee.Count == 0)
        {
            return null;
        }

        var target = Resolve(callee, bindings, VapourSynthCatalogIndex.Build(catalog));
        Symbol[] overloads = [..target.Declarations
            .Where(symbol => callee.Count == 1 || symbol.Kind == SymbolKind.Function)
            .Select(VapourSynthTypes.ForDisplay)];
        return overloads.Length > 0 ? new() { Overloads = overloads, ImplicitReceiver = target.Bound } : null;
    }

    // Finds the declarations that a dotted name leads to, for call insight and explorer insertion.
    private static CallTarget Resolve(IReadOnlyList<PathSegment> callee, DocumentBindings bindings,
        VapourSynthCatalogIndex index)
    {
        var name = callee[^1].Name;
        if (callee.Count == 1)
        {
            if (bindings.TryName(name, out var value))
            {
                return new(TypeRef.Root, value.Callable is { } callable ? [callable] : [], value.BoundReceiver);
            }

            Symbol[] functions = [..VisibleFunctions(bindings, name)];
            return new(TypeRef.Root, functions, false, functions.Any(symbol =>
                bindings.Scopes.Any(scope => scope.Start == symbol.Offset && scope.Enclosing == null)));
        }

        var receiver = VapourSynthTypeWalker.TypeOf([..callee.Take(callee.Count - 1)], bindings, index);
        var member = VapourSynthMembers.Find(receiver, name, bindings, index);
        return new(receiver, member == null ? [] : [member], VapourSynthTypes.IsBound(receiver));
    }

    // The declarations behind a callee, with the type they were found on, whether it supplies the first argument, and
    // whether the document defines them at module level.
    private readonly record struct CallTarget(TypeRef Receiver, IReadOnlyList<Symbol> Declarations, bool Bound,
        bool Defined = false);

    // Gets the callable declarations for a name in the active scope.
    private static IEnumerable<Symbol> VisibleFunctions(DocumentBindings bindings, string name) =>
        bindings.SymbolsNamed(name).Where(static symbol => symbol.Kind == SymbolKind.Function);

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
            return parameter == null ? null : TypeHover(name, path, ParameterType(parameter));
        }

        if (bindings.InFunctionHeader(path.Start) && path.Segments.Count == 0 &&
            IsParameterName(name, path.Start, bindings))
        {
            return null;
        }

        if (path.Segments.Count > 0)
        {
            var index = VapourSynthCatalogIndex.Build(catalog);
            var receiver = VapourSynthTypeWalker.TypeOf(path.Segments, bindings, index);
            var symbol = VapourSynthMembers.Find(receiver, name, bindings, index);
            if (symbol?.Kind == SymbolKind.Function)
            {
                return TypeHover(name, path, VapourSynthTypes.ForDisplay(symbol).Tip);
            }

            var tip = symbol?.Tip;
            if (!tip.HasValue())
            {
                var memberType = VapourSynthTypeWalker.TypeOf(WithName(path.Segments, name), bindings, index);
                tip = VapourSynthTypes.Display(memberType);
            }

            return TypeHover(name, path, tip);
        }

        var bound = bindings.TryName(name, out var typed);
        if ((!bound || bindings.IsFunctionName(name, path.Start, Comparison)) &&
            VisibleFunctions(bindings, name).FirstOrDefault() is { } function)
        {
            return TypeHover(name, path, VapourSynthTypes.ForDisplay(function).Tip);
        }

        if (!bound)
        {
            return null;
        }

        var shown = typed.Callable is { } alias ? VapourSynthTypes.DisplayAlias(alias, name) :
            new Symbol(name, null, SymbolKind.Local, ReturnType: VapourSynthTypes.Display(typed));
        return TypeHover(name, path, shown.Tip);
    }

    private HoverInfo? TypeHover(string name, CaretPath path, string? type) =>
        NamedArgumentHover.TypeHover(name, path, type, Comparison);

    private static string? ParameterType(string parameter)
    {
        var parsed = ParameterNames.ReadPython(parameter);
        var key = parsed.Type;
        if (!key.HasValue())
        {
            return null;
        }

        var display = VapourSynthTypes.DisplayType(parsed.Keyword, key);
        if (display.HasValue() && display != key)
        {
            return display;
        }

        var annotated = VapourSynthTypes.FromAnnotation(key);
        return annotated.IsUnknown ? display ?? key : VapourSynthTypes.Display(annotated);
    }

    private static bool IsParameterName(string name, int offset, DocumentBindings bindings)
    {
        foreach (var scope in bindings.Scopes)
        {
            if (offset >= scope.Start && offset < scope.HeaderEnd && scope.Names.ContainsKey(name))
            {
                return true;
            }
        }

        return false;
    }

    private void AddInstalled(List<BrowseGroup> groups, DocumentBindings bindings, HashSet<string> imported,
        CancellationToken token, string? documentPath)
    {
        if (_read == null)
        {
            return;
        }

        // A name bound to a value or a declaration cannot qualify a call into the package.
        var seen = new HashSet<string>(bindings.Names.Keys, StringComparer.Ordinal);
        seen.UnionWith(bindings.BufferSymbols.Select(symbol => symbol.Name));
        foreach (var name in ScriptPackages.Known.Concat(PackageNames(token)))
        {
            token.ThrowIfCancellationRequested();
            if (name is "vs" or "vapoursynth" || !seen.Add(name))
            {
                continue;
            }

            var package = Installed(name, documentPath, _read, token);
            if (package != null && imported.Add(package.Path) && package.Group.Functions.Count > 0)
            {
                groups.Add(package.Group);
            }
        }
    }

    // Reuses rendered rows while each cold package resolves its own independent graph.
    private InstalledPackageCache.Package? Installed(string name, string? documentPath, IIncludeSource read,
        CancellationToken token)
    {
        var version = _packages.Version;
        if (_packages.TryGet(documentPath, name, out var package))
        {
            return package;
        }

        if (VapourSynthModuleGraph.LoadPackage(name, documentPath, read, Lexer, token, Includes, out var complete) is { } loaded)
        {
            var functions = ScriptCalls(name, loaded.Id, loaded.Modules, token, name).ToImmutableArray();
            package = new(loaded.Id, new(name, functions, ModuleTip(VapourSynthTypes.Script(loaded.Id)), BrowseGroupKind.Module));
        }

        token.ThrowIfCancellationRequested();
        if (complete)
        {
            _packages.Add(documentPath, name, package, version);
        }

        return package;
    }

    // Lists the installed packages once until the next refresh.
    private IReadOnlyList<string> PackageNames(CancellationToken token)
    {
        if (_directory == null)
        {
            return [];
        }

        var version = _packages.Version;
        if (_packages.Names is { } known)
        {
            return known;
        }

        IReadOnlyList<string> names = [.._directory.Packages(token).Where(static name => name.HasText())];
        _packages.SetNames(names, version);
        return names;
    }

    private static IReadOnlyList<BrowseFunction> ScriptCalls(string qualifier, string script,
        IReadOnlyDictionary<string, IReadOnlyList<Symbol>> modules, CancellationToken token,
        string? import)
    {
        var items = new List<BrowseFunction>();
        var walking = new HashSet<string>(StringComparer.Ordinal);
        CollectScript(qualifier, script, modules, items, walking, token, import);
        items.Sort(CompareFunctions);
        return items;
    }

    private static void CollectScript(string qualifier, string script,
        IReadOnlyDictionary<string, IReadOnlyList<Symbol>> modules,
        List<BrowseFunction> items, HashSet<string> walking, CancellationToken token, string? import)
    {
        token.ThrowIfCancellationRequested();
        if (!walking.Add(script) || !modules.TryGetValue(script, out var members))
        {
            return;
        }

        foreach (var symbol in members)
        {
            var nested = symbol.ReturnType != null ? VapourSynthTypes.ScriptOf(new(symbol.ReturnType)) : null;
            if (symbol.Kind == SymbolKind.Function ||
                symbol.Kind is SymbolKind.Namespace or SymbolKind.Enum && nested == null)
            {
                var shown = VapourSynthTypes.ForDisplay(symbol);
                var name = shown.DisplayName;
                var call = shown.Kind == SymbolKind.Function;
                var insertion = qualifier + "." + name + (call ? "()" : "");
                items.Add(new(name, call ? shown.Signature : shown.Tip ?? "", insertion, Kind: shown.Kind)
                {
                    Origin = BrowseOrigin.Script(script, import)
                });
            }

            if (nested != null)
            {
                CollectScript(qualifier + "." + symbol.Name, nested, modules, items, walking, token, import);
            }
        }
    }

    // Builds native plugin rows or rows with a declaration in the current document.
    private static IReadOnlyList<BrowseFunction> Calls(IReadOnlyList<Symbol> symbols, string? ns)
    {
        var items = new List<BrowseFunction>();
        foreach (var symbol in symbols)
        {
            if (symbol.Kind != SymbolKind.Function || ns == null && symbol.Offset == null)
            {
                continue;
            }

            var shown = VapourSynthTypes.ForDisplay(symbol);
            var name = shown.DisplayName;
            var insert = ns == null ? name + "()" : "core." + ns + "." + name + "()";
            items.Add(new(name, shown.Signature, insert, shown.Offset)
            {
                Origin = ns == null ? BrowseOrigin.Document : BrowseOrigin.Native
            });
        }

        items.Sort(CompareFunctions);
        return items;
    }

    private static string? ModuleTip(TypeRef type)
    {
        var script = VapourSynthTypes.ScriptOf(type);
        if (script == null || VapourSynthModuleGraph.IsPlaceholder(script))
        {
            return null;
        }

        return VapourSynthTypes.Display(type);
    }

    private static int CompareGroups(BrowseGroup left, BrowseGroup right)
    {
        var leftLocal = left.Name == "This file";
        var rightLocal = right.Name == "This file";
        if (leftLocal != rightLocal)
        {
            return leftLocal ? -1 : 1;
        }

        return string.Compare(left.Name, right.Name, StringComparison.Ordinal);
    }

    private static int CompareFunctions(BrowseFunction left, BrowseFunction right) =>
        string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<PathSegment> WithName(IReadOnlyList<PathSegment> prefix, string name)
    {
        var segments = new PathSegment[prefix.Count + 1];
        for (var i = 0; i < prefix.Count; i++)
        {
            segments[i] = prefix[i];
        }

        segments[^1] = new() { Name = name, Kind = PathSegmentKind.Name };
        return segments;
    }
}
