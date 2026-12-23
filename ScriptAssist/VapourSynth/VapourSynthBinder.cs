using static HanumanInstitute.ScriptAssist.VapourSynth.VapourSynthBindingTargets;
using static HanumanInstitute.ScriptAssist.VapourSynth.VapourSynthClassRanges;
using static HanumanInstitute.ScriptAssist.VapourSynth.VapourSynthScopeLinks;

namespace HanumanInstitute.ScriptAssist.VapourSynth;

/// <summary>
/// Collects module aliases, core aliases, assignments, and annotations.
/// </summary>
internal static class VapourSynthBinder
{
    // A parsed Python module probes optional imports and aliases as well as existing files.
    internal const int PythonLookupLimit = 4096;

    // Skips compound statements whose suite is not bound. Declarations and other targets are handled earlier.
    private static readonly string[] SkippedKeywords =
    [
        "def", "if", "elif", "else", "while", "try", "finally", "return", "pass", "raise", "assert", "yield",
        "async", "lambda", "global"
    ];

    /// <summary>
    /// Last assignment at or before the caret wins; seeded <c>vs</c>/<c>core</c> names are overwritten when rebound.
    /// </summary>
    public static DocumentBindings Bind(PreparedDocument prepared, IReadOnlyList<Symbol> catalog, LexerOptions lexer,
        CancellationToken token, string? documentPath = null, IIncludeSource? read = null,
        IncludeCache<VapourSynthModuleParse>? includes = null)
    {
        var clean = prepared.Masked.Code;
        var quoted = prepared.Quoted;
        var statements = prepared.Statements;
        var scopes = FunctionScopes(clean, quoted, statements, token, out var innerAt);
        var definite = Unconditional(clean, statements, innerAt);
        var classes = ClassRanges(clean, statements, token);
        var session = new IncludeSession<VapourSynthModuleParse>(includes, read, lexer, token, PythonLookupLimit);
        var state = new VapourSynthBindingState(new(session), documentPath, VapourSynthCatalogIndex.Build(catalog),
            token, new(StringComparer.Ordinal), new(), scopes, new());
        state.Write("vs", VapourSynthTypes.Module);
        state.Write("vapoursynth", VapourSynthTypes.Module);
        state.Write("core", VapourSynthTypes.Core);
        foreach (var builtin in VapourSynthPythonPrelude.Builtins)
        {
            state.Write(builtin.Name, new TypeRef(builtin, false));
        }

        var deferred = new List<int>();
        for (var i = 0; i < statements.Count; i++)
        {
            if ((i & 63) == 0)
            {
                token.ThrowIfCancellationRequested();
            }

            var span = statements[i];
            var inner = innerAt[i];
            if (inner is { } self && self.Start == span.Start)
            {
                if (OwnedByClass(self.Start, classes, self.Enclosing))
                {
                    state.Enter(self.Enclosing, span.Start);
                    BindParameters(self, state);
                }
                else if (self.Enclosing == null)
                {
                    BindDefHeader(self, state);
                }
                else
                {
                    deferred.Add(i);
                    continue;
                }

                if (self.HeaderEnd < span.End)
                {
                    deferred.Add(i);
                }

                continue;
            }

            if (OwnedByClass(span.Start, classes, inner))
            {
                continue;
            }

            if (inner != null)
            {
                if (span.Start >= inner.HeaderEnd)
                {
                    deferred.Add(i);
                }

                continue;
            }

            state.Enter(null, span.Start);
            ApplyBody(quoted, span, state, definite[i]);
        }

        foreach (var i in deferred)
        {
            token.ThrowIfCancellationRequested();
            var span = statements[i];
            var inner = innerAt[i];
            if (inner is { } self && self.Start == span.Start)
            {
                if (self.Enclosing != null && !OwnedByClass(self.Start, classes, self.Enclosing))
                {
                    BindDefHeader(self, state);
                }

                BindDefBody(quoted, span, self, state);
                continue;
            }

            state.Enter(inner, span.Start);
            ApplyBody(quoted, span, state, definite[i]);
        }

        return state.Freeze(session);
    }

    /// <summary>
    /// Applies a logical statement in the current document or imported module. A <paramref name="definite"/> one
    /// always runs in its scope.
    /// </summary>
    internal static void ApplyBody(string quoted, StatementScanner.Span span, VapourSynthBindingState state,
        bool definite = false)
    {
        var start = span.Start;
        var end = span.End;
        if (PythonImport.Read(quoted, start, end) is { } import)
        {
            // A conditional import may be one of several alternatives, so it only adds what it resolves.
            ApplyImport(import, state, definite);
        }
        else if (Keyword(quoted, start, end, "from"))
        {
            return;
        }
        else if (Keyword(quoted, start, end, "del"))
        {
            Invalidate(Names(quoted, AfterKeyword(quoted, start, end, "del"), end, null), state);
        }
        else if (Keyword(quoted, start, end, "for"))
        {
            Invalidate(Names(quoted, AfterKeyword(quoted, start, end, "for"), end, "in"), state);
        }
        else if (Keyword(quoted, start, end, "class"))
        {
            var i = AfterKeyword(quoted, start, end, "class");
            if (TryIdent(quoted, ref i, end, out var name))
            {
                state.Write(name, TypeRef.Unknown);
            }
        }
        else if (Keyword(quoted, start, end, "with"))
        {
            foreach (var (expression, alias) in WithAliases(quoted, start, end))
            {
                state.Write(alias, state.Infer(expression, out _));
            }
        }
        else if (Keyword(quoted, start, end, "except"))
        {
            InvalidateExceptAlias(quoted, start, end, state);
        }
        else if (!SkippedKeywords.Any(word => Keyword(quoted, start, end, word)))
        {
            TryAssign(quoted, span, state);
        }
    }

    /// <summary>
    /// Applies import aliases and resolves dependencies against the traversal graph.
    /// </summary>
    internal static void ApplyImport(PythonImport import, VapourSynthBindingState state, bool definite = false)
    {
        if (import.From == null)
        {
            foreach (var (source, alias, explicitAlias) in import.Names)
            {
                BindImportedModule(source, alias, explicitAlias, state, definite);
            }
        }
        else if (import.From is "vapoursynth" or "vs")
        {
            foreach (var (source, alias, _) in import.Names)
            {
                var type = source == "core" ? VapourSynthTypes.Core : VapourSynthTypes.FromAnnotation(source);
                if (!type.IsUnknown)
                {
                    state.Write(alias, type);
                }
            }
        }
        else
        {
            ImportFrom(import, state, definite);
        }
    }

    // Binds a plain or dotted import and exposes its namespace where callers can browse it.
    private static void BindImportedModule(string imported, string alias, bool explicitAlias,
        VapourSynthBindingState state, bool definite)
    {
        if (imported is "vapoursynth" or "vs")
        {
            state.Write(alias, VapourSynthTypes.Module);
            return;
        }

        if (VapourSynthPythonPrelude.TryModule(imported, explicitAlias, out var prelude))
        {
            state.Write(alias, prelude);
            return;
        }

        if (state.Graph.Load(imported, state.DocumentPath) is not { } loaded)
        {
            // A dotted import leaves its root package usable.
            if (definite && (explicitAlias || !imported.Contains('.', StringComparison.Ordinal)))
            {
                state.Forget(alias);
            }

            return;
        }

        var id = !explicitAlias && imported.Contains('.', StringComparison.Ordinal)
            ? LinkDotted(imported, loaded.Id, state)
            : AdoptModuleId(alias, loaded.Id, imported, state);
        WriteModule(alias, id, state, state.ExportsAliases);
    }

    // Binds a module value and optionally its browseable namespace.
    private static void WriteModule(string alias, string id, VapourSynthBindingState state, bool export)
    {
        var type = VapourSynthTypes.Script(id);
        state.Write(alias, type, export ? new(alias, null, SymbolKind.Namespace, ReturnType: type.Id) : null);
    }

    // Links a dotted path to its root without publishing a separate write for each prefix.
    private static string LinkDotted(string imported, string moduleId, VapourSynthBindingState state)
    {
        var graph = state.Graph;
        var documentPath = state.DocumentPath;
        var parts = imported.Split('.');
        var root = parts[0];
        var rootId = graph.Load(root, documentPath)?.Id ?? NamespaceId(documentPath, root);
        rootId = AdoptModuleId(root, rootId, root, state);

        var parentId = rootId;
        for (var i = 1; i < parts.Length; i++)
        {
            var prefix = string.Join('.', parts, 0, i + 1);
            var id = i == parts.Length - 1 ? moduleId :
                graph.Load(prefix, documentPath)?.Id ?? NamespaceId(documentPath, prefix);
            parentId = graph.AddChild(parentId, parts[i], id);
        }

        return rootId;
    }

    // Preserves child exports when a resolved package takes over its synthetic prefix.
    private static string AdoptModuleId(string alias, string id, string specifier, VapourSynthBindingState state)
    {
        if (state.Names.TryGetValue(alias, out var existing) && VapourSynthTypes.ScriptOf(existing) is { } oldId &&
            VapourSynthModuleGraph.IsPlaceholder(oldId) && !VapourSynthModuleGraph.IsPlaceholder(id) &&
            PlaceholderPackage(oldId).Equals(RootPackage(specifier), StringComparison.Ordinal))
        {
            state.Graph.Merge(id, oldId);
        }

        return id;
    }

    private static string PlaceholderPackage(string id)
    {
        var separator = id.LastIndexOf("::", StringComparison.Ordinal);
        var prefix = separator < 0 ? id : id[(separator + 2)..];
        return RootPackage(prefix);
    }

    private static string RootPackage(string specifier)
    {
        var dot = specifier.IndexOf('.');
        return dot < 0 ? specifier : specifier[..dot];
    }

    private static string NamespaceId(string? documentPath, string prefix) =>
        (documentPath ?? "") + "::" + prefix;

    private static void TryAssign(string quoted, StatementScanner.Span span, VapourSynthBindingState state)
    {
        if (ReadAssignment(quoted, span.Start, span.End) is not { Augmented: false } assignment)
        {
            return;
        }

        if (assignment.Unpacks)
        {
            foreach (var name in Names(quoted, assignment.Target.Start.Value, assignment.Target.End.Value, null))
            {
                state.Assign(name, TypeRef.Unknown, assignment.Target, span.End);
            }

            return;
        }

        var type = ResolveAnnotation(quoted[assignment.Annotation].Trim(), state.Environment);
        var targets = new List<Range> { assignment.Target };
        var rhs = "";
        var decided = false;
        if (assignment.ValueStart >= 0)
        {
            var valueStart = assignment.ValueStart;
            while (ReadChainedTarget(quoted, ref valueStart, span.End) is { } chained)
            {
                targets.Add(chained);
            }

            rhs = quoted[valueStart..span.End].Trim();
            var inferred = state.Infer(rhs, out decided);
            if (!inferred.IsUnknown)
            {
                type = inferred;
            }
        }
        else if (type.IsUnknown)
        {
            return;
        }

        foreach (var target in targets)
        {
            var name = quoted[target];
            if (!type.IsUnknown || decided || !KeepPreviousType(name, state.Names, rhs, span.Unclosed))
            {
                state.Assign(name, type, target, span.End);
            }
        }
    }

    internal static string? ResolveAnnotationId(string? annotation, DocumentBindings? bindings)
    {
        var type = ResolveAnnotation(annotation, bindings);
        return type.IsUnknown ? null : type.Id;
    }

    private static TypeRef ResolveAnnotation(string? annotation, DocumentBindings? bindings)
    {
        var type = VapourSynthTypes.FromAnnotation(annotation);
        if (!type.IsUnknown)
        {
            return type;
        }

        var ident = VapourSynthTypes.AnnotationName(annotation);
        if (ident != null && bindings?.TryName(ident, out var aliased) == true)
        {
            return aliased;
        }

        return type;
    }

    // Clears names rebound to a value that is not inferred.
    private static void Invalidate(IEnumerable<string> names, VapourSynthBindingState state)
    {
        foreach (var name in names)
        {
            state.Write(name, TypeRef.Unknown);
        }
    }

    private static void InvalidateExceptAlias(string quoted, int start, int end, VapourSynthBindingState state)
    {
        var i = AfterKeyword(quoted, start, end, "except");
        var colon = ExpressionParts.IndexOutsideBrackets(quoted, ':', i, end);
        var header = quoted[i..(colon < 0 ? end : colon)];
        if (ParameterNames.TryAlias(header, out _, out var alias) && BufferLexer.IsIdentifierToken(alias))
        {
            state.Write(alias, TypeRef.Unknown);
        }
    }

    // Retains value inference during unresolved writes and clears stale aliases on complete assignments.
    private static bool KeepPreviousType(string name, Dictionary<string, TypeRef> names,
        string rhs, bool unclosed)
    {
        if (!names.TryGetValue(name, out var previous) || previous.IsUnknown)
        {
            return false;
        }

        var alias = previous.Callable != null || previous == VapourSynthTypes.Module ||
            previous == VapourSynthTypes.Core || VapourSynthTypes.ScriptOf(previous) != null ||
            VapourSynthTypes.NamespaceOf(previous) != null || VapourSynthPythonPrelude.Members(previous) != null;
        return !alias || unclosed || !HasCompleteValue(rhs);
    }

    // Treats an RHS that is still being typed as pending, including unfinished strings.
    private static bool HasCompleteValue(string rhs)
    {
        if (rhs.Length == 0 || rhs[^1] is '.' or '+' or '-' or '*' or '/' or '%' or '|' or '&' or '^' or '~' or
            '<' or '>' or '=' or ':' or '!' or '\\')
        {
            return false;
        }

        var i = 0;
        for (var quote = rhs.AsSpan().IndexOfAny('"', '\''); quote >= 0;
            quote = rhs.AsSpan(i).IndexOfAny('"', '\''))
        {
            i += quote;
            if (!StatementScanner.SkipStringLiteral(rhs, ref i, rhs.Length))
            {
                return false;
            }
        }

        return true;
    }

    // Resolves the header in its enclosing environment before publishing the callable.
    private static void BindDefHeader(BindingScope self, VapourSynthBindingState state)
    {
        state.Enter(self.Enclosing, self.Start);
        var returnType = ResolveAnnotationId(self.ReturnAnnotation, state.Environment);
        BindParameters(self, state);
        state.Enter(self.Enclosing, self.Start);
        state.Write(self.Name, null,
            new(self.Name, self.Parameters as string[] ?? [..self.Parameters], ReturnType: returnType, Offset: self.Start));
    }

    private static void BindDefBody(string quoted, StatementScanner.Span span, BindingScope self,
        VapourSynthBindingState state)
    {
        var i = self.HeaderEnd;
        SkipWs(quoted, ref i, span.End);
        if (i < span.End)
        {
            state.Enter(self, i);
            TryAssign(quoted, span with { Start = i }, state);
        }
    }

    // Types every parameter in the enclosing scope, then introduces them into their own.
    private static void BindParameters(BindingScope scope, VapourSynthBindingState state)
    {
        var environment = state.Environment;
        var parameters = new List<(string Name, TypeRef Type)>();
        foreach (var parameter in scope.Parameters)
        {
            var text = parameter.Trim();
            var parsed = ParameterNames.ReadPython(text);
            if (parsed.Name is { } name)
            {
                parameters.Add((name, parsed.Variadic ? TypeRef.Unknown : ParameterType(text, parsed, environment, state)));
            }
        }

        state.Enter(scope, scope.Start);
        foreach (var (name, type) in parameters)
        {
            state.Write(name, type);
        }
    }

    // Resolves the annotation, default expression, or the conventional clip and core parameters.
    private static TypeRef ParameterType(string text, ParameterNames.PythonParameter parsed,
        DocumentBindings environment, VapourSynthBindingState state)
    {
        var type = ResolveAnnotation(parsed.Type, environment);
        if (type.IsUnknown && parsed.DefaultOffset >= 0)
        {
            type = state.Infer(text[(parsed.DefaultOffset + 1)..].Trim(), out _);
        }

        return !type.IsUnknown ? type :
            parsed.Name == "clip" ? VapourSynthTypes.VideoNode :
            parsed.Name == "core" ? VapourSynthTypes.Core : type;
    }

    // Applies explicit imports and public wildcard re-exports to the selected scope.
    private static void ImportFrom(PythonImport import, VapourSynthBindingState state, bool definite)
    {
        var imported = import.From!;
        var script = VapourSynthPythonPrelude.TryModule(imported, true, out _)
            ? null
            : state.Graph.Load(imported, state.DocumentPath);
        foreach (var (source, alias, _) in import.Names)
        {
            if (VapourSynthPythonPrelude.TryMember(imported, source, out var member))
            {
                if (member.Kind == SymbolKind.Namespace)
                {
                    state.Write(alias, new TypeRef(member.ReturnType!));
                }
                else
                {
                    Export(member, alias, state);
                }
            }
            else if (source == "*")
            {
                if (script == null || state.Symbols.Owns(script.Value.Members))
                {
                    continue;
                }

                foreach (var symbol in script.Value.Members)
                {
                    if (!symbol.Name.StartsWith('_'))
                    {
                        Export(symbol, symbol.Name, state);
                    }
                }
            }
            else if (script is { } module && module.Members.TryGet(source, out var match))
            {
                Export(match, alias, state);
            }
            else if (state.Graph.Load(JoinImport(imported, source), state.DocumentPath) is { } nested)
            {
                WriteModule(alias, nested.Id, state, export: true);
            }
            else if (definite)
            {
                state.Forget(alias);
            }
        }
    }

    private static string JoinImport(string imported, string source)
    {
        if (imported.Length == 0)
        {
            return source;
        }

        return imported.All(static c => c == '.') ? imported + source : imported + "." + source;
    }

    // Imported namespaces contribute both a value and its browseable symbol.
    private static void Export(Symbol symbol, string alias, VapourSynthBindingState state)
    {
        var script = VapourSynthTypes.ScriptOf(new(symbol.ReturnType ?? ""));
        state.Write(alias, script == null ? null : VapourSynthTypes.Script(script),
            symbol.Name == alias ? symbol : symbol with { Name = alias });
    }
}
