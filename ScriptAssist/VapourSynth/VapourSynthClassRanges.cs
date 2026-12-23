using static HanumanInstitute.ScriptAssist.VapourSynth.VapourSynthBindingTargets;

namespace HanumanInstitute.ScriptAssist.VapourSynth;

/// <summary>
/// Class body ranges and indent-based block ends for def/class headers.
/// </summary>
internal static class VapourSynthClassRanges
{
    /// <summary>
    /// A class header with its base-list span and the body reached from its suite delimiter.
    /// </summary>
    internal readonly record struct ClassRange(string Name, Range Bases, int HeaderEnd, Block? Body);

    /// <summary>
    /// The inclusive scope end, first statement outside the suite, and indent of a multiline body.
    /// </summary>
    internal readonly record struct Block(int End, int Next, int? Indent);

    /// <summary>
    /// Reads class headers and suite boundaries by declaration offset.
    /// </summary>
    public static Dictionary<int, ClassRange> ClassRanges(string clean,
        IReadOnlyList<StatementScanner.Span> statements, CancellationToken token)
    {
        var ranges = new Dictionary<int, ClassRange>();
        for (var i = 0; i < statements.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var span = statements[i];
            if (Keyword(clean, span.Start, span.End, "class") && ReadClass(clean, statements, i, token) is { } range)
            {
                ranges.Add(span.Start, range);
            }
        }

        return ranges;
    }

    /// <summary>
    /// Gets whether the nearest enclosing function or class at the offset is a class.
    /// </summary>
    public static bool OwnedByClass(int offset, IReadOnlyDictionary<int, ClassRange> classes, BindingScope? function)
    {
        foreach (var (start, range) in classes)
        {
            if (offset > start && range.Body.HasValue && offset <= range.Body.Value.End &&
                (function == null || start >= function.Start))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Finds an inline or indented suite's end and the interval of statements it owns.
    /// </summary>
    public static Block ReadBlock(string text, IReadOnlyList<StatementScanner.Span> statements, int index, int headerEnd)
    {
        var declaration = statements[index];
        var next = index + 1;
        var i = headerEnd;
        while (i < declaration.End && text[i] is ' ' or '\t')
        {
            i++;
        }

        var inline = i < declaration.End && text[i] is not '\n' and not '\r' ||
            headerEnd > declaration.Start && text[headerEnd - 1] == ':' &&
            next < statements.Count && LineStart(text, statements[next].Start) == LineStart(text, headerEnd);
        if (inline)
        {
            var end = declaration.End;
            while (next < statements.Count && LineStart(text, statements[next].Start) == LineStart(text, end))
            {
                end = statements[next++].End;
            }

            return new(end, next, null);
        }

        var headerIndent = IndentAt(text, declaration.Start);
        int? bodyIndent = null;
        for (; next < statements.Count; next++)
        {
            var start = LineStart(text, statements[next].Start);
            var indent = LineIndent(text, start);
            if (indent < (bodyIndent ?? headerIndent + 1))
            {
                return new(start == 0 ? headerEnd : start - 1, next, bodyIndent);
            }

            bodyIndent ??= indent;
        }

        return new(text.Length, next, bodyIndent);
    }

    /// <summary>
    /// Gets the indent of the physical line containing the offset.
    /// </summary>
    public static int IndentAt(string text, int offset) => LineIndent(text, LineStart(text, offset));

    /// <summary>
    /// Exports an explicit constructor or the class and its supported declared members.
    /// </summary>
    public static Symbol ClassExport(string quoted, string clean, int index, ClassRange range,
        IReadOnlyList<StatementScanner.Span> statements, IReadOnlyList<BindingScope?> innerAt)
    {
        var name = range.Name;
        if (range.Body.HasValue)
        {
            var body = range.Body.Value;
            var bases = range.Bases.Equals(default(Range)) ? [] :
                BaseIdents(clean, range.Bases.Start.Value, range.Bases.End.Value);
            var enumBase = bases.Any(IsEnumBase);
            List<string>? members = enumBase || bases.Any(static name => name is "ABC" or "Protocol") ? [] : null;
            if (members != null && !body.Indent.HasValue)
            {
                AddMembers(quoted, range.HeaderEnd, statements[index].End, members);
            }

            for (var i = index + 1; i < body.Next; i++)
            {
                var span = statements[i];
                if (body.Indent.HasValue && IndentAt(clean, span.Start) != body.Indent.Value)
                {
                    continue;
                }

                if (body.Indent.HasValue && innerAt[i] is { Name: "__init__" } constructor && constructor.Start == span.Start)
                {
                    return new(name, WithoutReceiver(constructor.Parameters));
                }

                if (members != null)
                {
                    AddMembers(quoted, span.Start, span.End, members);
                }
            }

            if (members is { Count: > 0 })
            {
                var isEnum = enumBase || name.EndsWith("Enum", StringComparison.Ordinal);
                return new(name, [..members], isEnum ? SymbolKind.Enum : SymbolKind.Namespace,
                    ReturnType: isEnum ? "Enum: " + string.Join(" | ", members) : "Class");
            }
        }

        return new(name, null, SymbolKind.Namespace, ReturnType: "Class");
    }

    // Collects simple and chained class assignments through the shared target reader.
    private static void AddMembers(string text, int start, int end, List<string> members)
    {
        if (ReadAssignment(text, start, end) is not { Augmented: false, Unpacks: false } assignment)
        {
            return;
        }

        Add(assignment.Target);
        var next = assignment.ValueStart;
        while (next >= 0 && ReadChainedTarget(text, ref next, end) is { } target)
        {
            Add(target);
        }

        void Add(Range target)
        {
            var name = text[target];
            if (!name.StartsWith('_') && ParameterNames.IsPythonImportName(name))
            {
                members.Add(name);
            }
        }
    }

    // Reads the final identifier of each positional base, ignoring type arguments.
    private static string[] BaseIdents(string text, int start, int end)
    {
        var names = new List<string>();
        var depth = 0;
        var ident = -1;
        var last = "";
        var skip = false;
        for (var i = start; i <= end; i++)
        {
            var c = i < end ? text[i] : ',';
            if (depth == 0 && ident >= 0 && (i == end || !BufferLexer.IsIdentifier(c)))
            {
                last = text[ident..i];
                ident = -1;
            }

            if (c is '[' or '(')
            {
                depth++;
                continue;
            }

            if (c is ']' or ')' && depth > 0)
            {
                depth--;
                continue;
            }

            if (depth != 0)
            {
                continue;
            }

            if (c == '=')
            {
                skip = true;
                ident = -1;
                last = "";
                continue;
            }

            if (i < end && BufferLexer.IsIdentifier(c) && (ident >= 0 || c is < '0' or > '9'))
            {
                if (ident < 0)
                {
                    ident = i;
                }

                continue;
            }

            if (c != ',')
            {
                continue;
            }

            if (!skip && last.Length > 0)
            {
                names.Add(last);
            }

            last = "";
            skip = false;
        }

        return [..names];
    }

    private static bool IsEnumBase(string name) =>
        name.Length > 0 && (name.EndsWith("Enum", StringComparison.Ordinal) ||
            name is "IntFlag" or "Flag");

    private static string[] WithoutReceiver(IReadOnlyList<string> parameters)
    {
        var skip = 0;
        if (parameters.Count > 0)
        {
            var first = ParameterNames.ReadPython(parameters[0]).Name;
            if (first is "self" or "cls")
            {
                skip = 1;
            }
        }

        if (skip == 0 && parameters is string[] exact)
        {
            return exact;
        }

        var rest = new string[parameters.Count - skip];
        for (var i = 0; i < rest.Length; i++)
        {
            rest[i] = parameters[i + skip];
        }

        return rest;
    }

    // Reads the class name and bases once, retaining the name during incomplete edits.
    private static ClassRange? ReadClass(string text, IReadOnlyList<StatementScanner.Span> statements, int index,
        CancellationToken token)
    {
        var span = statements[index];
        var i = AfterKeyword(text, span.Start, span.End, "class");
        if (!TryIdent(text, ref i, span.End, out var name))
        {
            return null;
        }

        SkipWs(text, ref i, span.End);
        if (i < span.End && text[i] == '[')
        {
            var typeParamsEnd = FunctionHeaders.Matching(text, i, span.End);
            if (typeParamsEnd < 0)
            {
                return new(name, default, span.End, null);
            }

            i = typeParamsEnd + 1;
            SkipWs(text, ref i, span.End);
        }

        var bases = default(Range);
        if (i < span.End && text[i] == '(')
        {
            var close = FunctionHeaders.Matching(text, i, span.End, token);
            if (close < 0)
            {
                return new(name, default, span.End, null);
            }

            bases = (i + 1)..close;
            i = close + 1;
        }

        var suite = ExpressionParts.IndexOutsideBrackets(text, ':', i, span.End);
        var headerEnd = suite < 0 ? i : suite + 1;
        return new(name, bases, headerEnd, ReadBlock(text, statements, index, headerEnd));
    }

    // Locates the physical line used to measure indentation.
    private static int LineStart(string text, int offset)
    {
        var i = offset;
        while (i > 0 && text[i - 1] is not '\n' and not '\r')
        {
            i--;
        }

        return i;
    }

    // Counts spaces and tabs for the editor's indentation comparison.
    private static int LineIndent(string text, int lineStart)
    {
        var n = 0;
        var i = lineStart;
        while (i < text.Length && text[i] is ' ' or '\t')
        {
            n += text[i] == '\t' ? 4 : 1;
            i++;
        }

        return n;
    }
}
