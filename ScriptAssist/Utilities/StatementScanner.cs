namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Splits a masked buffer into logical statements while tracking brackets and line continuations.
/// Offsets match the original document.
/// </summary>
internal static class StatementScanner
{
    /// <summary>
    /// A half-open statement span in UTF-16 offsets, including open delimiter state.
    /// </summary>
    internal readonly record struct Span(int Start, int End, bool Unclosed = false);

    /// <summary>
    /// Returns non-empty statements in <paramref name="code"/>. Strings and comments must already be masked.
    /// </summary>
    public static IReadOnlyList<Span> Scan(string code, CancellationToken token = default,
        ILanguage? language = null)
    {
        var spans = new List<Span>();
        Scan(code, language, token, spans, joins: null);
        return spans;
    }

    /// <summary>
    /// Returns non-empty statements and continuation flags from the same scan.
    /// </summary>
    public static IReadOnlyList<Span> ScanWithJoins(string code, CancellationToken token, ILanguage? language,
        out bool[] joins)
    {
        var spans = new List<Span>();
        joins = new bool[code.Length];
        Scan(code, language, token, spans, joins);
        return spans;
    }

    // Visits each logical statement and records only the requested results.
    private static void Scan(string code, ILanguage? language, CancellationToken token, List<Span>? spans, bool[]? joins)
    {
        var stack = new Stack<char>();
        var start = 0;
        while (start < code.Length)
        {
            var boundary = Read(code, start, stack, recoverDeclarations: true, language, token, joins);
            if (spans != null)
            {
                Add(spans, code, start, boundary);
            }

            start = boundary.Next;
        }
    }

    /// <summary>
    /// Reads a statement boundary without recovering from an unfinished header at a later declaration.
    /// The caller retains the original text for prologue and physical line checks.
    /// </summary>
    public static Boundary ReadForInsertion(LexedBuffer buffer, int start, Stack<char> delimiters)
    {
        var boundary = Read(buffer.Code, start, delimiters, recoverDeclarations: false, null, default);
        return boundary.Next == buffer.Code.Length && buffer.UnclosedString
            ? boundary with { Unclosed = true }
            : boundary;
    }

    /// <summary>
    /// Gets the statement end, next scan offset, and whether a delimiter is still open.
    /// </summary>
    internal readonly record struct Boundary(int End, int Next, bool Unclosed = false);

    /// <summary>
    /// Advances past a quoted string or to the recovery boundary of an unfinished string.
    /// </summary>
    public static bool SkipStringLiteral(ReadOnlySpan<char> text, ref int i, int end,
        bool stringEscapes = true, bool doubledQuotes = false)
    {
        var quote = text[i++];
        var triple = i + 1 < end && text[i] == quote && text[i + 1] == quote;
        if (triple)
        {
            i += 2;
        }

        while (i < end)
        {
            var c = text[i];
            if (!triple && c is ('\n' or '\r'))
            {
                return false;
            }

            i++;
            if (stringEscapes && c == '\\' && i < end)
            {
                if (text[i++] == '\r' && i < end && text[i] == '\n')
                {
                    i++;
                }
            }
            else if (c == quote)
            {
                if (!triple)
                {
                    if (!doubledQuotes || i >= end || text[i] != quote)
                    {
                        return true;
                    }

                    i++;
                    continue;
                }

                if (i + 1 < end && text[i] == quote && text[i + 1] == quote)
                {
                    i += 2;
                    return true;
                }
            }
        }

        return false;
    }

    // Find the next top-level separator in the position-preserving masked buffer.
    private static Boundary Read(string code, int start, Stack<char> stack, bool recoverDeclarations,
        ILanguage? language, CancellationToken token, bool[]? joins = null)
    {
        stack.Clear();
        for (var i = start; i < code.Length; i++)
        {
            if ((i & 4095) == 0)
            {
                token.ThrowIfCancellationRequested();
            }

            var c = code[i];
            if (c is '(' or '[' or '{')
            {
                stack.Push(c);
            }
            else if (c is ')' or ']' or '}')
            {
                Close(stack, c);
            }
            else if (c == ';' && stack.Count == 0)
            {
                return new(i, i + 1);
            }
            else if (c is '\n' or '\r')
            {
                var last = c == '\r' && i + 1 < code.Length && code[i + 1] == '\n' ? i + 1 : i;
                if (!Continues(code, i) &&
                    (stack.Count == 0 || recoverDeclarations && Recovers(code, last + 1, language)))
                {
                    return new(i, last + 1, stack.Count > 0);
                }

                if (joins != null)
                {
                    joins[i] = true;
                }

                i = last;
            }
        }

        return new(code.Length, code.Length, stack.Count > 0);
    }

    /// <summary>
    /// Marks newline starts that may be crossed as implicit or explicit continuations.
    /// </summary>
    public static bool[] Joins(string code, ILanguage? language = null, CancellationToken token = default)
    {
        var joins = new bool[code.Length];
        Scan(code, language, token, spans: null, joins);
        return joins;
    }

    /// <summary>
    /// Start of the logical statement containing <paramref name="caret"/>, using <paramref name="joins"/>.
    /// </summary>
    public static int StatementStart(string code, bool[] joins, int caret)
    {
        if (caret <= 0)
        {
            return 0;
        }

        var i = caret < code.Length ? caret : code.Length;
        while (i > 0)
        {
            i--;
            if (code[i] is not '\n' and not '\r')
            {
                continue;
            }

            var flag = i;
            if (code[i] == '\n' && i > 0 && code[i - 1] == '\r')
            {
                flag = i - 1;
            }

            if (flag < joins.Length && joins[flag])
            {
                continue;
            }

            return i + 1;
        }

        return 0;
    }

    /// <summary>
    /// Gets whether a line at <paramref name="lineStart"/> begins a language-specific declaration.
    /// Python recovers at <c>def</c>/<c>class</c> name prefixes; AviSynth at <c>function</c> name prefixes.
    /// </summary>
    private static bool Recovers(string code, int lineStart, ILanguage? language = null)
    {
        if (lineStart < 0 || lineStart >= code.Length)
        {
            return false;
        }

        var i = lineStart;
        while (i < code.Length && code[i] is ' ' or '\t')
        {
            i++;
        }

        var aviSynth = language?.Lexer.BackslashLineContinuations == true;
        if (aviSynth)
        {
            return Declaration(code, i, "function", StringComparison.OrdinalIgnoreCase);
        }

        return Declaration(code, i, "class", StringComparison.Ordinal) ||
            PythonHeaders.StartsDef(code, i, code.Length);
    }

    // Checks for a backslash immediately before a physical line break.
    private static bool Continues(string code, int newline)
    {
        var i = newline;
        while (i > 0 && code[i - 1] is ' ' or '\t')
        {
            i--;
        }

        return i > 0 && code[i - 1] == '\\';
    }

    /// <summary>
    /// Maps a closer to its opener, or <c>\0</c>.
    /// </summary>
    public static char Opening(char close) => close switch
    {
        ')' => '(',
        ']' => '[',
        '}' => '{',
        _ => '\0'
    };

    /// <summary>
    /// Pops mismatched openers until <paramref name="close"/> matches, then pops that opener.
    /// </summary>
    public static void Close(Stack<char> stack, char close)
    {
        var open = Opening(close);
        while (stack.Count > 0 && stack.Peek() != open)
        {
            stack.Pop();
        }

        if (stack.Count > 0)
        {
            stack.Pop();
        }
    }

    private static bool Declaration(string code, int offset, string keyword, StringComparison comparison)
    {
        if (!StartsKeyword(code, offset, keyword, comparison))
        {
            return false;
        }

        var i = offset + keyword.Length;
        while (i < code.Length && code[i] is ' ' or '\t')
        {
            i++;
        }

        var length = BufferLexer.ReadIdentifier(code.AsSpan(i));
        if (length == 0)
        {
            return false;
        }

        i += length;
        while (i < code.Length && code[i] is ' ' or '\t')
        {
            i++;
        }

        if (i >= code.Length || code[i] is '\n' or '\r')
        {
            return true;
        }

        if (code[i] == '(')
        {
            return true;
        }

        return keyword.Equals("class", StringComparison.Ordinal) && code[i] == ':';
    }

    private static bool StartsKeyword(string code, int offset, string word, StringComparison comparison)
    {
        if (offset < 0 || offset + word.Length > code.Length)
        {
            return false;
        }

        if (!code.AsSpan(offset, word.Length).Equals(word, comparison))
        {
            return false;
        }

        var after = offset + word.Length;
        return after == code.Length || !BufferLexer.IsIdentifier(code[after]);
    }

    private static void Add(List<Span> spans, string code, int start, Boundary boundary)
    {
        var end = boundary.End;
        while (start < end && char.IsWhiteSpace(code[start]))
        {
            start++;
        }

        if (end > start)
        {
            spans.Add(new(start, end, boundary.Unclosed));
        }
    }
}
