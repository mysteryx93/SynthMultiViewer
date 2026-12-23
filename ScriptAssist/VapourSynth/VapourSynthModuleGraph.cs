namespace HanumanInstitute.ScriptAssist.VapourSynth;

/// <summary>
/// Executes imported modules and owns their package aliases for one traversal.
/// </summary>
internal class VapourSynthModuleGraph(IncludeSession<VapourSynthModuleParse> includes)
{
    internal const int PackageLookupLimit = 2 * VapourSynthBinder.PythonLookupLimit;

    private readonly Dictionary<string, IReadOnlyList<Symbol>> _modules = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SymbolList> _executed = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets whether a module identity is a synthetic package prefix.
    /// </summary>
    public static bool IsPlaceholder(string id) => id.Contains("::", StringComparison.Ordinal);

    /// <summary>
    /// Gets the live members for inference or the published member lists after binding.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Symbol>> Modules => _modules;

    /// <summary>
    /// Executes a module once per resolved path, exposing members reached so far to cycles.
    /// </summary>
    public LoadedScript? Load(string imported, string? documentPath)
    {
        if (imported is "vapoursynth" or "vs" || !includes.TryDepth())
        {
            return null;
        }

        try
        {
            if (!includes.TryResolve(imported, documentPath, out var path, out var entry))
            {
                return null;
            }

            if (_executed.TryGetValue(path, out var existing))
            {
                _modules[path] = existing;
                return new LoadedScript(path, existing);
            }

            var members = new SymbolList();
            _modules[path] = members;
            _executed[path] = members;
            FillModule(entry, path, members);
            return new LoadedScript(path, members);
        }
        finally
        {
            includes.LeaveDepth();
        }
    }

    // Applies statements in execution order so cycles see only declarations reached so far.
    private void FillModule(VapourSynthModuleParse entry, string path, SymbolList members)
    {
        var names = new Dictionary<string, TypeRef>(StringComparer.Ordinal);
        if (entry.UsesInference)
        {
            names.Add("vs", VapourSynthTypes.Module);
            names.Add("vapoursynth", VapourSynthTypes.Module);
            names.Add("core", VapourSynthTypes.Core);
        }

        var state = new VapourSynthBindingState(this, path, VapourSynthCatalogIndex.Build([]), includes.Token, names, members);
        foreach (var statement in entry.Statements)
        {
            includes.Token.ThrowIfCancellationRequested();
            if (statement.Declaration is { } declaration)
            {
                if (statement.Annotation is { } annotation)
                {
                    var returnType = VapourSynthBinder.ResolveAnnotationId(annotation, state.Environment);
                    if (returnType != null)
                    {
                        declaration = declaration with { ReturnType = returnType };
                    }
                }

                state.Write(declaration.Name, null, declaration);
                continue;
            }

            if (statement.Import is { } import)
            {
                VapourSynthBinder.ApplyImport(import, state);
                continue;
            }

            var text = statement.Text;
            VapourSynthBinder.ApplyBody(text, new(0, text.Length, statement.Unclosed), state);
        }
    }

    /// <summary>
    /// Moves the exports of a synthetic prefix onto its replacement and redirects every lookup of the prefix.
    /// </summary>
    public void Merge(string into, string placeholder)
    {
        var dest = MutableModule(into);
        if (!_modules.TryGetValue(placeholder, out var src) || ReferenceEquals(src, dest))
        {
            return;
        }

        // Redirecting first ends a merge that reaches the same prefix again through its children.
        foreach (var id in _modules.Keys)
        {
            if (ReferenceEquals(_modules[id], src))
            {
                _modules[id] = dest;
            }
        }

        foreach (var symbol in src)
        {
            UpsertMember(dest, symbol);
        }
    }

    /// <summary>
    /// Attaches a child to a package, returning its identity after merging placeholder exports.
    /// </summary>
    public string AddChild(string parent, string child, string childId)
    {
        var members = MutableModule(parent);
        UpsertMember(members, new(child, null, SymbolKind.Namespace, ReturnType: VapourSynthTypes.Script(childId).Id));
        return members.TryGet(child, out var member)
            ? VapourSynthTypes.ScriptOf(new(member.ReturnType ?? "")) ?? childId
            : childId;
    }

    // Combines a synthetic prefix with the module that replaces it. Two resolved files stay separate.
    private void UpsertMember(SymbolList members, Symbol incoming)
    {
        if (members.TryGet(incoming.Name, out var existing) &&
            VapourSynthTypes.ScriptOf(new(existing.ReturnType ?? "")) is { } existingId &&
            VapourSynthTypes.ScriptOf(new(incoming.ReturnType ?? "")) is { } incomingId && existingId != incomingId)
        {
            if (IsPlaceholder(incomingId))
            {
                Merge(existingId, incomingId);
                return;
            }

            if (IsPlaceholder(existingId))
            {
                Merge(incomingId, existingId);
            }
        }

        members.Replace(incoming);
    }

    // Every entry in the graph stays mutable until the traversal finishes.
    private SymbolList MutableModule(string id)
    {
        if (_modules.TryGetValue(id, out var members))
        {
            return (SymbolList)members;
        }

        var created = new SymbolList();
        _modules.Add(id, created);
        return created;
    }

    /// <summary>
    /// Publishes the final member lists without retaining the mutable symbol indexes.
    /// </summary>
    public void Freeze()
    {
        foreach (var key in _modules.Keys)
        {
            _modules[key] = ((SymbolList)_modules[key]).Freeze();
        }
    }

    /// <summary>
    /// Loads one installed package with its own budget and cycle state.
    /// </summary>
    internal static (string Id, IReadOnlyDictionary<string, IReadOnlyList<Symbol>> Modules)? LoadPackage(string specifier, string? documentPath, IIncludeSource read,
        LexerOptions lexer, CancellationToken token, IncludeCache<VapourSynthModuleParse> cache, out bool complete)
    {
        var session = new IncludeSession<VapourSynthModuleParse>(cache, read, lexer, token, PackageLookupLimit,
            IncludeCache<VapourSynthModuleParse>.ImportGraphLimit);
        var graph = new VapourSynthModuleGraph(session);
        var loaded = graph.Load(specifier, documentPath);
        complete = !session.ReadLimitReached;
        return loaded is { Members.Count: > 0 } module ? (module.Id, graph.Modules) : null;
    }

    /// <summary>
    /// Exposes the members of one resolved module during traversal.
    /// </summary>
    internal readonly record struct LoadedScript(string Id, SymbolList Members);
}
