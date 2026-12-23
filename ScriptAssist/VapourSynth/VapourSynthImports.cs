using static HanumanInstitute.ScriptAssist.VapourSynth.VapourSynthBindingTargets;

namespace HanumanInstitute.ScriptAssist.VapourSynth;

/// <summary>
/// Places a top-level <c>import module</c> so an explorer insert is valid.
/// </summary>
internal static class VapourSynthImports
{
    /// <summary>
    /// Writes a column-0 import after the shebang, encoding, docstring, and existing imports.
    /// </summary>
    public static TextInsertion Place(string text, string module)
    {
        var offset = HeaderEnd(text);
        var nl = Newline(text);
        var line = "import " + module + nl;
        return new(offset, offset > 0 && text[offset - 1] is not ('\n' or '\r') ? nl + line : line);
    }

    // Finds the end of the header, keeping statements that share a logical line with an import together.
    private static int HeaderEnd(string text)
    {
        var (masked, quoted) = BufferLexer.MaskViews(text, VapourSynthLanguage.LexerOptions, trackLiterals: false,
            maskStringNewlines: true);
        var delimiters = new Stack<char>();
        var firstLineEnd = AfterPhysicalLine(text, 0);
        var secondLineEnd = AfterPhysicalLine(text, firstLineEnd);
        var insert = 0;
        var header = true;
        var lineStart = false;
        // Set while an import shares its logical line with later statements, which must stay together.
        var pending = false;
        var i = 0;
        while (i < text.Length && (header || pending))
        {
            SkipHorizontal(text, ref i);
            if (i >= text.Length)
            {
                break;
            }

            if (text[i] is '\n' or '\r')
            {
                i = AfterNewline(text, i);
                insert = pending ? i : insert;
                pending = false;
                continue;
            }

            lineStart = i == 0 || text[i - 1] is '\n' or '\r' || pending && lineStart;
            var start = i;
            var statement = StatementScanner.ReadForInsertion(masked, i, delimiters);
            i = statement.Next;
            var end = statement.End;
            var separated = end < text.Length && text[end] == ';';
            if (pending && !separated)
            {
                insert = statement.Unclosed ? insert : i;
                pending = false;
            }

            if (!header || !lineStart)
            {
                continue;
            }

            if (text[start] == '#')
            {
                insert = start < firstLineEnd && StartsWith(text, start, "#!") ||
                    start < secondLineEnd && IsEncoding(text, start, end) ? i : insert;
            }
            else if (IsString(text, start) || Keyword(quoted, start, end, "import") || Keyword(quoted, start, end, "from"))
            {
                if (statement.Unclosed)
                {
                    break;
                }

                pending = separated;
                insert = separated ? insert : i;
            }
            else
            {
                header = false;
            }
        }

        return pending ? text.Length : insert;
    }

    private static bool IsString(string text, int start)
    {
        SkipHorizontal(text, ref start);
        if (start < text.Length && text[start] is 'f' or 'r' or 'b' or 'u' or 'F' or 'R' or 'B' or 'U')
        {
            start++;
            if (start < text.Length && text[start] is 'r' or 'f' or 'b' or 'R' or 'F' or 'B')
            {
                start++;
            }
        }

        return start < text.Length && text[start] is '"' or '\'';
    }

    private static bool IsEncoding(string text, int start, int end)
    {
        SkipHorizontal(text, ref start);
        if (start >= end || text[start] != '#')
        {
            return false;
        }

        var comment = text[start..end];
        return comment.Contains("coding:", StringComparison.OrdinalIgnoreCase) ||
            comment.Contains("coding=", StringComparison.OrdinalIgnoreCase);
    }

    private static bool StartsWith(string text, int start, string value)
    {
        SkipHorizontal(text, ref start);
        return start + value.Length <= text.Length &&
            text.AsSpan(start, value.Length).Equals(value, StringComparison.Ordinal);
    }

    private static void SkipHorizontal(string text, ref int i)
    {
        while (i < text.Length && text[i] is ' ' or '\t' or '\f')
        {
            i++;
        }
    }

    private static int AfterNewline(string text, int i)
    {
        if (i < text.Length && text[i] == '\r')
        {
            i++;
        }

        if (i < text.Length && text[i] == '\n')
        {
            i++;
        }

        return i;
    }

    private static int AfterPhysicalLine(string text, int i)
    {
        while (i < text.Length && text[i] is not ('\n' or '\r'))
        {
            i++;
        }

        return AfterNewline(text, i);
    }

    private static string Newline(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r')
            {
                return i + 1 < text.Length && text[i + 1] == '\n' ? "\r\n" : "\r";
            }

            if (text[i] == '\n')
            {
                return "\n";
            }
        }

        return Environment.NewLine;
    }
}
