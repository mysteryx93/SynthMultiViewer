namespace HanumanInstitute.ScriptAssist.VapourSynth;

/// <summary>
/// Lists members offered for a typed VapourSynth receiver.
/// </summary>
internal static class VapourSynthMembers
{
    /// <summary>
    /// Catalog functions stay off the statement root so <c>Crop</c> does not leak at the start of a line.
    /// </summary>
    public static IReadOnlyList<Symbol> Of(TypeRef type, IReadOnlyList<Symbol> keywords, DocumentBindings bindings, VapourSynthCatalogIndex index)
    {
        if (type.IsRoot)
        {
            return Root(keywords, bindings);
        }
        if (Declared(type, bindings) is not { } members)
        {
            return VapourSynthTypes.NamespaceOf(type) is not { } ns ? [] :
                VapourSynthTypes.IsBound(type) ? index.Functions(ns, true, VapourSynthTypes.BoundNode(type)) :
                index.Functions(ns, false);
        }

        return type == VapourSynthTypes.Core ? Concat(members, index.Namespaces) :
            VapourSynthTypes.IsNode(type) ? Concat(members, index.BoundNamespaces(type)) :
            VapourSynthTypes.ScriptOf(type) != null ? DisplayAll(members) : members;
    }

    /// <summary>
    /// Finds a member of <paramref name="receiver"/> by the identifier used in source.
    /// Bound plugin lookups stay filtered to the receiver node.
    /// </summary>
    public static Symbol? Find(TypeRef receiver, string name, DocumentBindings bindings,
        VapourSynthCatalogIndex index)
    {
        if (name.Length == 0)
        {
            return null;
        }

        if (Declared(receiver, bindings) is not { } members)
        {
            return VapourSynthTypes.NamespaceOf(receiver) is not { } ns ? null :
                VapourSynthTypes.IsBound(receiver) ? index.FindFunction(ns, name, true, VapourSynthTypes.BoundNode(receiver)) :
                index.FindFunction(ns, name, false);
        }

        return Named(members, name) ?? (receiver == VapourSynthTypes.Core ? index.FindNamespace(name, false) :
            VapourSynthTypes.IsNode(receiver) ? index.FindNamespace(name, true, receiver) : null);
    }

    // Selects the members a receiver declares itself. Plugin namespaces stay in the catalog index, so null
    // means that only the index can answer.
    private static IReadOnlyList<Symbol>? Declared(TypeRef type, DocumentBindings bindings)
    {
        if (VapourSynthTypes.ScriptOf(type) is { } script)
        {
            return bindings.ScriptModules.TryGetValue(script, out var members) ? members : [];
        }

        return TypeNameMembers(type) ?? (
            type == VapourSynthTypes.Module ? VapourSynthHostTypes.ModuleMembers :
            type == VapourSynthTypes.Core ? VapourSynthHostTypes.CoreMembers :
            type == VapourSynthTypes.VideoNode ? VapourSynthHostTypes.VideoNodeMembers :
            type == VapourSynthTypes.AudioNode ? VapourSynthHostTypes.AudioNodeMembers :
            type == VapourSynthTypes.Format ? VapourSynthHostTypes.FormatMembers :
            type == VapourSynthTypes.VideoFrame ? VapourSynthHostTypes.VideoFrameMembers :
            VapourSynthPythonPrelude.Members(type));
    }

    private static IReadOnlyList<Symbol>? TypeNameMembers(TypeRef type)
    {
        var snapshot = type.Callable;
        if (snapshot is not { Parameters: { Length: > 0 } names } ||
            snapshot.Kind is not (SymbolKind.Namespace or SymbolKind.Enum))
        {
            return null;
        }

        var items = new Symbol[names.Length];
        for (var i = 0; i < names.Length; i++)
        {
            items[i] = new(names[i], null, SymbolKind.Property);
        }

        return items;
    }

    private static Symbol? Named(IReadOnlyList<Symbol> symbols, string name) =>
        BindingVisibility.Matching(symbols, name, StringComparer.Ordinal).FirstOrDefault();

    private static IReadOnlyList<Symbol> Root(IReadOnlyList<Symbol> keywords, DocumentBindings bindings)
    {
        var items = new List<Symbol>(keywords.Count + bindings.Names.Count + bindings.BufferSymbols.Count);
        foreach (var symbol in keywords)
        {
            if (!bindings.Names.ContainsKey(symbol.Name))
            {
                items.Add(symbol);
            }
        }

        foreach (var symbol in bindings.BufferSymbols)
        {
            if (!bindings.Names.ContainsKey(symbol.Name))
            {
                items.Add(VapourSynthTypes.ForDisplay(symbol));
            }
        }

        foreach (var pair in bindings.Names)
        {
            var function = pair.Value.Callable;
            if (function != null)
            {
                items.Add(VapourSynthTypes.DisplayAlias(function, pair.Key));
                continue;
            }

            items.Add(new(pair.Key, null, SymbolKind.Local,
                ReturnType: VapourSynthTypes.Display(pair.Value) ?? pair.Value.Id));
        }
        return items;
    }

    private static IReadOnlyList<Symbol> DisplayAll(IReadOnlyList<Symbol> members)
    {
        List<Symbol>? mapped = null;
        for (var i = 0; i < members.Count; i++)
        {
            var display = VapourSynthTypes.ForDisplay(members[i]);
            if (ReferenceEquals(display, members[i]))
            {
                continue;
            }

            mapped ??= [..members];
            mapped[i] = display;
        }

        return mapped ?? members;
    }

    private static IReadOnlyList<Symbol> Concat(IReadOnlyList<Symbol> left, IReadOnlyList<Symbol> right)
    {
        if (right.Count == 0) { return left; }

        var items = new List<Symbol>(left.Count + right.Count);
        items.AddRange(left);
        items.AddRange(right);
        return items;
    }
}
