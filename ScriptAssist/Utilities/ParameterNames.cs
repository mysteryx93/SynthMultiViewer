using HanumanInstitute.ScriptAssist.AviSynth;

namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Reads argument names from catalog parameter strings.
/// </summary>
internal static class ParameterNames
{
    /// <summary>
    /// Returns the argument name for Python <c>radius: Optional[int] = None</c> or native
    /// VapourSynth <c>left:int:opt</c> forms.
    /// </summary>
    public static string? OfPython(string parameter) => ReadPython(parameter.AsSpan().Trim()).Keyword;

    /// <summary>
    /// Reads a Python or native VapourSynth parameter with its annotation and default boundary.
    /// Offsets are relative to the supplied text.
    /// </summary>
    public static PythonParameter ReadPython(ReadOnlySpan<char> parameter)
    {
        var colon = -1;
        var typeEnd = parameter.Length;
        var equals = -1;
        var depth = 0;
        for (var i = 0; i < parameter.Length; i++)
        {
            var c = parameter[i];
            if (c is '"' or '\'')
            {
                StatementScanner.SkipStringLiteral(parameter, ref i, parameter.Length);
                i--;
            }
            else if (c is '(' or '[' or '{')
            {
                depth++;
            }
            else if (c is ')' or ']' or '}' && depth > 0)
            {
                depth--;
            }
            else if (depth == 0 && c == '=' && IsKeywordAssign(parameter, i))
            {
                equals = i;
                typeEnd = Math.Min(typeEnd, i);
                break;
            }
            else if (depth == 0 && c == ':')
            {
                if (colon < 0)
                {
                    colon = i;
                }
                else if (typeEnd == parameter.Length)
                {
                    typeEnd = i;
                }
            }
        }

        var nameEnd = colon >= 0 ? colon : equals >= 0 ? equals : parameter.Length;
        var nameText = parameter[..nameEnd].Trim();
        var variadic = nameText.StartsWith("*", StringComparison.Ordinal);
        if (variadic)
        {
            var stars = nameText.StartsWith("**", StringComparison.Ordinal) ? 2 : 1;
            nameText = nameText[stars..].Trim();
        }

        var type = colon < 0 ? default : parameter[(colon + 1)..typeEnd].Trim();
        return new(Identifier(nameText), type.IsEmpty ? null : type.ToString(), equals, variadic);
    }

    /// <summary>
    /// Keeps bindable names separate from keyword names, which can be escaped for native signatures.
    /// </summary>
    internal readonly record struct PythonParameter(string? Name, string? Type, int DefaultOffset, bool Variadic)
    {
        /// <summary>
        /// Gets the name accepted in a keyword argument.
        /// </summary>
        public string? Keyword => Variadic ? null : EscapeKeyword(Name);
    }

    /// <summary>
    /// Classifies a parameter in list order and updates whether later names are keyword-only.
    /// </summary>
    public static ParameterKind Classify(string parameter, ref bool keywordOnly)
    {
        var text = parameter.Trim();
        if (text == "/")
        {
            return ParameterKind.Separator;
        }

        if (text == "*")
        {
            keywordOnly = true;
            return ParameterKind.Separator;
        }

        if (text.StartsWith("**", StringComparison.Ordinal))
        {
            return ParameterKind.Kwargs;
        }

        if (text.StartsWith("*", StringComparison.Ordinal))
        {
            keywordOnly = true;
            return ParameterKind.Varargs;
        }

        return keywordOnly ? ParameterKind.KeywordOnly : ParameterKind.Positional;
    }

    /// <summary>
    /// Gets whether <paramref name="written"/> names <paramref name="parameterName"/>, including a
    /// native VapourSynth trailing <c>_</c> alias when the catalog name has none and
    /// <paramref name="nativeAlias"/> is set.
    /// </summary>
    public static bool ArgumentEquals(string parameterName, string written, StringComparison comparison,
        bool nativeAlias = false)
    {
        if (parameterName.Equals(written, comparison))
        {
            return true;
        }

        return nativeAlias && !parameterName.EndsWith('_') && written.Length == parameterName.Length + 1 &&
            written.EndsWith('_') &&
            parameterName.AsSpan().Equals(written.AsSpan(0, parameterName.Length), comparison);
    }

    /// <summary>
    /// Splits a trailing <c>as</c> alias, accepting any whitespace around the keyword.
    /// </summary>
    public static bool TryAlias(string text, out string source, out string alias)
    {
        var asAt = LastAsKeyword(text);
        if (asAt < 0)
        {
            source = text.Trim();
            alias = source;
            return false;
        }

        source = text[..asAt].Trim();
        alias = text[(asAt + 2)..].Trim();
        return source.Length > 0 && alias.Length > 0;
    }

    private static int LastAsKeyword(string text)
    {
        var last = -1;
        for (var i = 0; i + 2 <= text.Length; i++)
        {
            if (text[i] != 'a' || text[i + 1] != 's')
            {
                continue;
            }

            if (i > 0 && !char.IsWhiteSpace(text[i - 1]))
            {
                continue;
            }

            if (i + 2 < text.Length && !char.IsWhiteSpace(text[i + 2]))
            {
                continue;
            }

            last = i;
        }

        return last;
    }

    /// <summary>
    /// Returns the argument name for AviSynth <c>int [left]</c> / <c>int "left"</c> / <c>clip c</c>.
    /// </summary>
    public static string? OfAviSynth(string parameter)
    {
        var text = parameter.Trim();
        if (text.Length == 0 || text[0] == '*')
        {
            return null;
        }

        var bracket = IndexOfAviSynthOptional(text);
        if (bracket >= 0)
        {
            var end = text.IndexOf(']', bracket + 1);
            if (end > bracket + 1)
            {
                return Identifier(text[(bracket + 1)..end].Trim()) ?? text[(bracket + 1)..end].Trim();
            }
        }

        var quote = text.IndexOf('"');
        if (quote >= 0)
        {
            var end = text.IndexOf('"', quote + 1);
            if (end > quote + 1)
            {
                return text[(quote + 1)..end];
            }
        }

        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2)
        {
            return Identifier(parts[^1]);
        }

        if (parts.Length == 1 && !AviSynthTypes.IsTypeName(parts[0]))
        {
            return Identifier(parts[0]);
        }

        return null;
    }

    /// <summary>
    /// Returns the AviSynth type word from <c>int [height]</c> / <c>clip c</c>, without the name.
    /// </summary>
    public static string? AviSynthType(string parameter)
    {
        var word = AviSynthTypeWord(parameter);
        return AviSynthTypes.IsTypeName(word) ? word.ToString() : null;
    }

    /// <summary>
    /// Reads the leading type word before repetition and optional argument markers.
    /// </summary>
    internal static ReadOnlySpan<char> AviSynthTypeWord(ReadOnlySpan<char> parameter, bool includeRepeat = false)
    {
        var text = parameter.TrimStart();
        var i = 0;
        while (i < text.Length && (char.IsLetter(text[i]) || text[i] == '_'))
        {
            i++;
        }

        if (includeRepeat && i > 0 && i < text.Length && text[i] is '*' or '+')
        {
            i++;
        }

        return text[..i];
    }

    /// <summary>
    /// Gets whether an AviSynth type word carries its native repetition marker.
    /// </summary>
    internal static bool IsAviSynthRepeating(string parameter)
    {
        var type = AviSynthTypeWord(parameter, includeRepeat: true);
        return type.Length > 1 && type[^1] is '*' or '+' && AviSynthTypes.IsTypeName(type[..^1]);
    }

    /// <summary>
    /// Splits a parameter list on commas that are not inside <c>()</c>, <c>[]</c>, or quotes.
    /// AviSynth has no escapes or <c>lambda</c>, so it passes false for <paramref name="python"/>.
    /// </summary>
    public static string[] Split(string inside, bool python = true)
    {
        var items = new List<string>();
        var start = 0;
        var depth = 0;
        for (var i = 0; i < inside.Length; i++)
        {
            var c = inside[i];
            if (c is '"' or '\'')
            {
                StatementScanner.SkipStringLiteral(inside, ref i, inside.Length, python, doubledQuotes: !python);
                i--;
            }
            else if (python && IsLambdaKeyword(inside, i))
            {
                i = SkipLambdaHeader(inside, i, inside.Length);
            }
            else if (c is '(' or '[' or '{')
            {
                depth++;
            }
            else if (c is ')' or ']' or '}' && depth > 0)
            {
                depth--;
            }
            else if (c == ',' && depth == 0)
            {
                Add(items, inside[start..i]);
                start = i + 1;
            }
        }

        Add(items, inside[start..]);
        return items.ToArray();
    }

    /// <summary>
    /// Gets whether <paramref name="index"/> is the <c>lambda</c> keyword.
    /// </summary>
    internal static bool IsLambdaKeyword(string text, int index)
    {
        const string word = "lambda";
        if (index < 0 || index + word.Length > text.Length)
        {
            return false;
        }

        if (index > 0 && BufferLexer.IsIdentifier(text[index - 1]))
        {
            return false;
        }

        if (!text.AsSpan(index, word.Length).Equals(word, StringComparison.Ordinal))
        {
            return false;
        }

        var after = index + word.Length;
        return after == text.Length || !BufferLexer.IsIdentifier(text[after]);
    }

    /// <summary>
    /// Skips a lambda parameter list and returns the index of its <c>:</c>, or <paramref name="end"/>.
    /// </summary>
    internal static int SkipLambdaHeader(string text, int start, int end)
    {
        if (!IsLambdaKeyword(text, start))
        {
            return start;
        }

        var i = start + 6;
        var depth = 0;
        for (; i < end; i++)
        {
            var c = text[i];
            if (c is '"' or '\'')
            {
                StatementScanner.SkipStringLiteral(text, ref i, end);
                i--;
                continue;
            }

            if (c is '(' or '[' or '{')
            {
                depth++;
                continue;
            }

            if (c is ')' or ']' or '}' && depth > 0)
            {
                depth--;
                continue;
            }

            if (c == ':' && depth == 0)
            {
                return i;
            }
        }

        return end;
    }

    /// <summary>
    /// Gets whether the caret is at the start of an argument (empty or a lone identifier).
    /// </summary>
    public static bool AtArgumentStart(string current)
    {
        var text = current.AsSpan().Trim();
        return text.IsEmpty || Identifier(text) != null;
    }

    /// <summary>
    /// Index of a keyword <c>=</c> leftover marker for call-scanner reuse.
    /// </summary>
    internal static bool IsKeywordAssign(ReadOnlySpan<char> text, int index)
    {
        if (index < 0 || index >= text.Length || text[index] != '=')
        {
            return false;
        }

        if (index + 1 < text.Length && text[index + 1] == '=')
        {
            return false;
        }

        return index == 0 || text[index - 1] is not ('=' or '!' or '<' or '>');
    }

    private static int IndexOfAviSynthOptional(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '[')
            {
                continue;
            }

            if (i == 0 || char.IsWhiteSpace(text[i - 1]))
            {
                return i;
            }
        }

        return -1;
    }

    private static readonly HashSet<string> PythonKeywords = new(StringComparer.Ordinal)
    {
        "False", "None", "True", "and", "as", "assert", "async", "await", "break", "class", "continue",
        "def", "del", "elif", "else", "except", "finally", "for", "from", "global", "if", "import", "in",
        "is", "lambda", "nonlocal", "not", "or", "pass", "raise", "return", "try", "while", "with", "yield"
    };

    /// <summary>
    /// Returns whether <paramref name="name"/> can appear as a Python import identifier.
    /// </summary>
    internal static bool IsPythonImportName(string name) =>
        BufferLexer.IsIdentifierToken(name) && !PythonKeywords.Contains(name);

    private static string? EscapeKeyword(string? name) =>
        name != null && PythonKeywords.Contains(name) ? name + "_" : name;

    // Converts a complete identifier to the name used by parameter metadata.
    private static string? Identifier(ReadOnlySpan<char> text) =>
        BufferLexer.IsIdentifierToken(text) ? text.ToString() : null;

    private static void Add(List<string> items, string piece)
    {
        var value = piece.Trim();
        if (value.Length > 0)
        {
            items.Add(value);
        }
    }
}
