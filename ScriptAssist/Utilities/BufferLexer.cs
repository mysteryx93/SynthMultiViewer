using System.Collections;
using System.Text.RegularExpressions;

namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Position-preserving lexer; offsets remain AvaloniaEdit UTF-16 offsets.
/// </summary>
internal static partial class BufferLexer
{
    /// <summary>
    /// Recognizes UTF-16 identifier characters, including combining marks and surrogate pairs.
    /// </summary>
    public static bool IsIdentifier(char c) => char.IsLetterOrDigit(c) || c == '_' || char.IsSurrogate(c) ||
        char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;

    /// <summary>
    /// Gets whether a character can begin an identifier in the editor.
    /// </summary>
    public static bool IsIdentifierStart(char c) => IsIdentifier(c) && !char.IsDigit(c);

    /// <summary>
    /// Gets the length of the identifier starting at the beginning of this span.
    /// </summary>
    public static int ReadIdentifier(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty || !IsIdentifierStart(text[0]))
        {
            return 0;
        }

        var i = 1;
        while (i < text.Length && IsIdentifier(text[i]))
        {
            i++;
        }

        return i;
    }

    /// <summary>
    /// Gets whether the span contains exactly one identifier.
    /// </summary>
    public static bool IsIdentifierToken(ReadOnlySpan<char> text) =>
        !text.IsEmpty && ReadIdentifier(text) == text.Length;

    /// <summary>
    /// Blanks comments and strings while preserving original document offsets.
    /// </summary>
    public static LexedBuffer Mask(string text, LexerOptions options,
        CancellationToken token = default, bool trackLiterals = true) =>
        Scan(text, options, token, trackLiterals, maskStringNewlines: false, keepQuoted: false, out _);

    /// <summary>
    /// Builds a masked buffer and a comment-free view with strings preserved in one scan.
    /// </summary>
    public static (LexedBuffer Masked, string Quoted) MaskViews(string text, LexerOptions options,
        CancellationToken token = default, bool trackLiterals = true, bool maskStringNewlines = false)
    {
        var masked = Scan(text, options, token, trackLiterals, maskStringNewlines,
            keepQuoted: true, out var quoted);
        return (masked, quoted);
    }

    // Applies comment and continuation edits to both views and string edits only to the masked view.
    private static LexedBuffer Scan(string text, LexerOptions options, CancellationToken token,
        bool trackLiterals, bool maskStringNewlines, bool keepQuoted, out string quoted)
    {
        if (options.BackslashLineContinuations)
        {
            text = JoinBackslashLines(text);
        }

        var code = text.ToCharArray();
        char[]? quotedCode = null;
        var quote = '\0';
        var triple = false;
        var line = false;
        var block = new Stack<char>();
        var literal = trackLiterals ? new BitArray(text.Length + 1) : null;

        var i = 0;
        for (; i < text.Length; i++)
        {
            if ((i & 4095) == 0)
            {
                token.ThrowIfCancellationRequested();
            }

            Mark(i);
            var c = text[i];
            var next = i + 1 < text.Length ? text[i + 1] : '\0';
            if (line)
            {
                if (c is '\n' or '\r')
                {
                    line = false;
                }
                else
                {
                    Hide(i);
                }
                continue;
            }

            if (block.Count > 0)
            {
                Hide(i);
                if (IsBlockClose(block.Peek(), c, next))
                {
                    Consume();
                    Hide(i);
                    block.Pop();
                }
                else if (TryOpenBlock(c, next, options, out var nested))
                {
                    Consume();
                    Hide(i);
                    block.Push(nested);
                }
                continue;
            }

            if (quote != '\0')
            {
                if (!triple && c is '\n' or '\r')
                {
                    quote = '\0';
                    continue;
                }

                HideString(i);
                if (options.StringEscapes && c == '\\' && next != '\0')
                {
                    Consume();
                    HideString(i);
                    if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        Consume();
                        HideString(i);
                    }

                    continue;
                }

                if (c == quote)
                {
                    if (triple)
                    {
                        if (next == quote && i + 2 < text.Length && text[i + 2] == quote)
                        {
                            Consume();
                            HideString(i);
                            Consume();
                            HideString(i);
                            quote = '\0';
                        }
                    }
                    else if (options.DoubledQuotes && next == quote)
                    {
                        Consume();
                        HideString(i);
                    }
                    else
                    {
                        quote = '\0';
                    }
                }
                continue;
            }

            if (options.HashLineComments && c == '#')
            {
                line = true;
                Mark(i);
                Hide(i);
            }
            else if (TryOpenBlock(c, next, options, out var marker))
            {
                block.Push(marker);
                Mark(i);
                Hide(i);
                Consume();
                Hide(i);
            }
            else if (c == '"' || (options.SingleQuotes && c == '\''))
            {
                quote = c;
                triple = options.TripleQuotes && next == c && i + 2 < text.Length && text[i + 2] == c;
                Mark(i);
                HideString(i);
                if (triple)
                {
                    Consume();
                    HideString(i);
                    Consume();
                    HideString(i);
                }
            }
            else if (options.PythonLineContinuations && c == '\\' && TryPythonContinuation(text, i, out var last))
            {
                var length = last - i + 1;
                code.AsSpan(i, length).Fill(' ');
                if (keepQuoted)
                {
                    (quotedCode ??= text.ToCharArray()).AsSpan(i, length).Fill(' ');
                }

                i = last;
            }
        }

        var inLiteral = quote != '\0' || line || block.Count > 0;
        if (literal != null)
        {
            literal[text.Length] = inLiteral;
        }

        quoted = quotedCode == null ? text : new(quotedCode);
        return new(new(code), inLiteral) { LiteralAt = literal, UnclosedString = quote != '\0' };

        void Consume()
        {
            i++;
            Mark(i);
        }

        void Mark(int index)
        {
            if (literal != null && (uint)index < (uint)literal.Length)
            {
                literal[index] = quote != '\0' || line || block.Count > 0;
            }
        }

        void HideString(int index)
        {
            if (maskStringNewlines || text[index] is not ('\r' or '\n'))
            {
                code[index] = ' ';
            }
        }

        void Hide(int index)
        {
            if (text[index] is '\r' or '\n')
            {
                return;
            }

            code[index] = ' ';
            if (keepQuoted)
            {
                (quotedCode ??= text.ToCharArray())[index] = ' ';
            }
        }
    }

    /// <summary>
    /// Turns AviSynth <c>\</c> line continuations into spaces of the same length.
    /// </summary>
    public static string JoinBackslashLines(string text) =>
        BackslashLine().Replace(text, static match => new(' ', match.Length));

    private static bool TryPythonContinuation(string text, int backslash, out int last)
    {
        var j = backslash + 1;
        while (j < text.Length && text[j] is ' ' or '\t')
        {
            j++;
        }

        last = backslash;
        if (j >= text.Length || text[j] is not ('\r' or '\n'))
        {
            return false;
        }

        last = text[j] == '\r' && j + 1 < text.Length && text[j + 1] == '\n' ? j + 1 : j;
        return true;
    }

    [GeneratedRegex(@"\\[ \t]*\r?\n[ \t]*\\?|\r?\n[ \t]*\\")]
    private static partial Regex BackslashLine();

    /// <summary>
    /// Closer markers: <c>*</c> is <c>*/</c>, <c>]</c> is <c>]/</c>, <c>[</c> is <c>*]</c>.
    /// </summary>
    private static bool TryOpenBlock(char c, char next, LexerOptions options, out char marker)
    {
        if (c == '/' && next == '*' && options.SlashStarBlocks)
        {
            marker = '*';
            return true;
        }

        if (c == '/' && next == '[' && options.SlashBracketBlocks)
        {
            marker = ']';
            return true;
        }

        if (c == '[' && next == '*' && options.StarBracketBlocks)
        {
            marker = '[';
            return true;
        }

        marker = '\0';
        return false;
    }

    private static bool IsBlockClose(char marker, char c, char next) =>
        marker == '*' && c == '*' && next == '/' ||
        marker == ']' && c == ']' && next == '/' ||
        marker == '[' && c == '*' && next == ']';
}
