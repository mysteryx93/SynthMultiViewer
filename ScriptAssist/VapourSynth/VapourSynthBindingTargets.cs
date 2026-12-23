namespace HanumanInstitute.ScriptAssist.VapourSynth;

/// <summary>
/// Names bound by assignment, <c>del</c>, <c>for</c>, <c>def</c>, <c>class</c>, and <c>with</c> targets.
/// </summary>
internal static class VapourSynthBindingTargets
{
    /// <summary>
    /// Identifier spans bound on the left-hand side of a statement, stopping at <paramref name="stop"/>.
    /// </summary>
    public static IEnumerable<(int Start, int Length)> Spans(string text, int start, int end, string? stop)
    {
        var i = start;
        while (i < end)
        {
            SkipWs(text, ref i, end);
            if (i >= end || stop != null && Keyword(text, i, end, stop))
            {
                yield break;
            }

            if (text[i] is ',' or '*')
            {
                i++;
                continue;
            }

            if (text[i] is '"' or '\'')
            {
                SkipString(text, ref i, end);
                continue;
            }

            if (text[i] is '(' or '[')
            {
                var close = text[i] == '(' ? ')' : ']';
                var innerEnd = SkipBalanced(text, i, end, text[i], close);
                foreach (var inner in Spans(text, i + 1, innerEnd - (innerEnd > i ? 1 : 0), null))
                {
                    yield return inner;
                }

                i = innerEnd;
                continue;
            }

            var ident = i;
            if (!TryIdentSpan(text, ref i, end, out var length))
            {
                i++;
                continue;
            }

            SkipWs(text, ref i, end);
            if (i < end && text[i] is '.' or '[' or '(')
            {
                SkipTrailers(text, ref i, end);
                continue;
            }

            yield return (ident, length);
        }
    }

    /// <summary>
    /// Bound identifier names; used by the binder.
    /// </summary>
    public static IEnumerable<string> Names(string text, int start, int end, string? stop)
    {
        foreach (var (at, length) in Spans(text, start, end, stop))
        {
            yield return text.Substring(at, length);
        }
    }

    /// <summary>
    /// Describes the target and optional annotation and value of a Python assignment.
    /// </summary>
    internal readonly record struct Assignment(Range Target, Range Annotation, int ValueStart, bool Unpacks, bool Augmented);

    /// <summary>
    /// Reads a local target or unpacking targets, ignoring attribute and subscript assignments.
    /// </summary>
    public static Assignment? ReadAssignment(string text, int start, int end)
    {
        var equals = ExpressionParts.AssignmentEquals(text, start, end);
        var augmented = equals > start && text[equals - 1] is '*' or '+' or '-' or '/' or '%' or '&' or '|' or '^' or '@' or ':';
        var targetEnd = equals < 0 ? end : augmented ? equals - 1 : equals;
        if (!TryTargetSpan(text, start, targetEnd, out var targetStart, out var limit))
        {
            return null;
        }

        var i = targetStart;
        var hasName = TryIdentSpan(text, ref i, limit, out var length);
        SkipWs(text, ref i, limit);
        var valueStart = equals < 0 ? -1 : equals + 1;
        if (valueStart >= 0)
        {
            SkipWs(text, ref valueStart, end);
            if (text[targetStart] is '[' or '*' || hasName && i < limit && text[i] == '*' ||
                ExpressionParts.IndexOutsideBrackets(text, ',', targetStart, limit) >= 0)
            {
                return new(targetStart..limit, default, valueStart, Unpacks: true, augmented);
            }
        }

        if (!hasName || i < limit && text[i] != ':' || i == limit && valueStart < 0)
        {
            return null;
        }

        var annotation = i < limit ? (i + 1)..limit : default;
        return new(targetStart..(targetStart + length), annotation, valueStart, Unpacks: false, augmented);
    }

    /// <summary>
    /// Reads the next simple target in a chained assignment, advancing past its equals sign.
    /// </summary>
    public static Range? ReadChainedTarget(string text, ref int start, int end)
    {
        var i = start;
        if (!TryIdentSpan(text, ref i, end, out var length))
        {
            return null;
        }

        var target = start..(start + length);
        SkipWs(text, ref i, end);
        if (i >= end || !ParameterNames.IsKeywordAssign(text, i))
        {
            return null;
        }

        start = i + 1;
        SkipWs(text, ref start, end);
        return target;
    }

    // Normalizes parenthesized targets while keeping offsets into the document.
    private static bool TryTargetSpan(string quoted, int start, int limit, out int innerStart, out int innerEnd)
    {
        innerStart = start;
        innerEnd = limit;
        SkipWs(quoted, ref innerStart, innerEnd);
        while (innerEnd > innerStart && char.IsWhiteSpace(quoted[innerEnd - 1]))
        {
            innerEnd--;
        }

        while (innerStart < innerEnd && quoted[innerStart] == '(')
        {
            var close = SkipBalanced(quoted, innerStart, innerEnd, '(', ')');
            if (close != innerEnd)
            {
                break;
            }

            innerStart++;
            innerEnd--;
            SkipWs(quoted, ref innerStart, innerEnd);
            while (innerEnd > innerStart && char.IsWhiteSpace(quoted[innerEnd - 1]))
            {
                innerEnd--;
            }
        }

        return innerStart < innerEnd;
    }

    /// <summary>
    /// Reads bound names and their expressions from plain or parenthesized with headers.
    /// </summary>
    public static IEnumerable<(string Expression, string Alias)> WithAliases(string text, int start, int end)
    {
        start = AfterKeyword(text, start, end, "with");
        var colon = ExpressionParts.IndexOutsideBrackets(text, ':', start, end);
        var header = ExpressionParts.UnwrapParentheses(text[start..(colon < 0 ? end : colon)]);
        foreach (var part in ParameterNames.Split(header))
        {
            var i = 0;
            if (ParameterNames.TryAlias(part, out var expression, out var alias) &&
                TryIdentSpan(alias, ref i, alias.Length, out _) && i == alias.Length)
            {
                yield return (expression, alias);
            }
        }
    }

    public static bool Keyword(string text, int start, int end, string word)
    {
        SkipWs(text, ref start, end);
        if (end - start < word.Length ||
            !text.AsSpan(start, word.Length).Equals(word, StringComparison.Ordinal))
        {
            return false;
        }

        var after = start + word.Length;
        return after == end || !BufferLexer.IsIdentifier(text[after]);
    }

    public static int AfterKeyword(string text, int start, int end, string word)
    {
        var i = start + word.Length;
        SkipWs(text, ref i, end);
        return i;
    }

    public static void SkipWs(string text, ref int i, int end)
    {
        while (i < end && char.IsWhiteSpace(text[i]))
        {
            i++;
        }
    }

    public static bool TryIdentSpan(string text, ref int i, int end, out int length)
    {
        length = i < end ? BufferLexer.ReadIdentifier(text.AsSpan(i, end - i)) : 0;
        i += length;
        return length > 0;
    }

    public static bool TryIdent(string text, ref int i, int end, out string name)
    {
        var start = i;
        if (!TryIdentSpan(text, ref i, end, out var length))
        {
            name = "";
            return false;
        }

        name = text.Substring(start, length);
        return true;
    }

    public static int SkipBalanced(string text, int start, int end, char open, char close)
    {
        var depth = 1;
        var i = start + 1;
        while (i < end && depth > 0)
        {
            if (text[i] is '"' or '\'')
            {
                SkipString(text, ref i, end);
                continue;
            }

            if (text[i] == open)
            {
                depth++;
            }
            else if (text[i] == close)
            {
                depth--;
            }

            i++;
        }

        return i;
    }

    /// <summary>
    /// Skips a quoted value when reading Python binding targets.
    /// </summary>
    public static void SkipString(string text, ref int i, int end) =>
        StatementScanner.SkipStringLiteral(text, ref i, end);

    private static void SkipTrailers(string text, ref int i, int end)
    {
        while (i < end)
        {
            SkipWs(text, ref i, end);
            if (i >= end)
            {
                return;
            }

            if (text[i] == '.')
            {
                i++;
                SkipWs(text, ref i, end);
                TryIdentSpan(text, ref i, end, out _);
                continue;
            }

            if (text[i] is '[' or '(')
            {
                var close = text[i] == '[' ? ']' : ')';
                i = SkipBalanced(text, i, end, text[i], close);
                continue;
            }

            return;
        }
    }
}
