using System.Text.RegularExpressions;

namespace HanumanInstitute.ScriptAssist.AviSynth;

/// <summary>
/// Parses AviSynth <c>function Name(...)</c> headers from script text.
/// </summary>
internal static class AviSynthFunctions
{
    /// <summary>
    /// Returns declared functions with header offsets from a file's aligned source views.
    /// </summary>
    internal static IReadOnlyList<AviSynthFunctionSpan> Spans(string clean, string quoted,
        CancellationToken token = default)
    {
        var buffer = new List<AviSynthFunctionSpan>();
        var matches = AviSynthPatterns.Functions().Matches(clean);
        for (var i = 0; i < matches.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var match = matches[i];
            var open = match.Index + match.Length - 1;
            var limit = i + 1 < matches.Count ? matches[i + 1].Index : clean.Length;
            var close = FunctionHeaders.Matching(clean, open, limit, token);
            var end = close < 0 ? limit : close;
            if (end <= open)
            {
                continue;
            }

            var inside = AviSynthPatterns.Whitespace().Replace(quoted[(open + 1)..end], " ");
            var parameters = ParameterNames.Split(inside, python: false);
            buffer.Add(new(new(match.Groups[1].Value, parameters),
                match.Index, close < 0 ? Math.Max(open, end - 1) : close));
        }

        return buffer;
    }

    /// <summary>
    /// Appends available imports and returns the files read for them, or null without an include source.
    /// </summary>
    internal static IncludeSession<AviSynthInclude>? AddImports(IEnumerable<string> specifiers, string? documentPath, IIncludeSource? read,
        List<Symbol> buffer, HashSet<string> visited, LexerOptions lexer, CancellationToken token,
        IncludeCache<AviSynthInclude>? includes = null)
    {
        if (read == null)
        {
            return null;
        }

        var session = new IncludeSession<AviSynthInclude>(includes, read, lexer, token);
        foreach (var specifier in specifiers)
        {
            LoadSpecifier(specifier, documentPath, buffer, visited, session);
        }

        return session;
    }

    // Appends local overloads before dependencies, once per resolved file.
    private static void LoadSpecifier(string specifier, string? fromPath, List<Symbol> buffer,
        HashSet<string> visited, IncludeSession<AviSynthInclude> includes)
    {
        if (!includes.TryDepth())
        {
            return;
        }

        try
        {
            if (!includes.TryResolve(specifier, fromPath, out var path, out var entry) || !visited.Add(path))
            {
                return;
            }

            buffer.AddRange(entry.Members);
            foreach (var import in entry.Imports)
            {
                LoadSpecifier(import, path, buffer, visited, includes);
            }
        }
        finally
        {
            includes.LeaveDepth();
        }
    }

    /// <summary>
    /// Enumerates import specifiers from an AviSynth file's aligned source views.
    /// </summary>
    internal static IEnumerable<string> ImportSpecifiers(string clean, string quoted, CancellationToken token)
    {
        foreach (Match match in AviSynthPatterns.Import().Matches(quoted))
        {
            token.ThrowIfCancellationRequested();
            if (match.Index >= clean.Length || !char.IsLetter(clean[match.Index]))
            {
                continue;
            }

            yield return match.Groups[1].Success && match.Groups[1].Length > 0
                ? match.Groups[1].Value
                : match.Groups[2].Value.Replace("\"\"", "\"", StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Merges parsed user-function headers into a native catalog; compiled plugins keep native signatures.
    /// </summary>
    public static IReadOnlyList<Symbol> UnionByName(IReadOnlyList<Symbol> native, IReadOnlyList<Symbol> parsed)
    {
        var result = new List<Symbol>(native.Count + parsed.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parsedLookup = parsed.ToLookup(symbol => symbol.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var group in native.GroupBy(symbol => symbol.Name, StringComparer.OrdinalIgnoreCase))
        {
            seen.Add(group.Key);
            var parsedGroup = parsedLookup[group.Key].ToList();
            var nativeGroup = group.ToList();
            result.AddRange(EnrichGroup(nativeGroup, parsedGroup));
        }

        foreach (var group in parsedLookup)
        {
            if (seen.Add(group.Key))
            {
                result.AddRange(group);
            }
        }

        return result;
    }

    private static IReadOnlyList<Symbol> EnrichGroup(List<Symbol> nativeGroup, List<Symbol> parsedGroup)
    {
        if (parsedGroup.Count == 0)
        {
            return nativeGroup;
        }

        if (nativeGroup.Count == 1 && parsedGroup.Count == 1 && !HasNamedParameter(nativeGroup[0]) &&
            HasNamedParameter(parsedGroup[0]) && MatchingTypes(nativeGroup[0], parsedGroup[0], prefix: true))
        {
            return parsedGroup;
        }

        var used = new HashSet<int>();
        var enriched = new List<Symbol>(nativeGroup.Count);
        foreach (var nativeSymbol in nativeGroup)
        {
            var match = -1;
            if (!HasNamedParameter(nativeSymbol))
            {
                for (var i = 0; i < parsedGroup.Count; i++)
                {
                    if (used.Contains(i) || !HasNamedParameter(parsedGroup[i]) ||
                        !MatchingTypes(nativeSymbol, parsedGroup[i]))
                    {
                        continue;
                    }

                    match = i;
                    break;
                }
            }

            if (match >= 0)
            {
                used.Add(match);
                enriched.Add(parsedGroup[match]);
            }
            else
            {
                enriched.Add(nativeSymbol);
            }
        }

        return enriched;
    }

    // Compares the shared parameter prefix while retaining native repetition markers.
    private static bool MatchingTypes(Symbol native, Symbol parsed, bool prefix = false)
    {
        var a = native.Parameters ?? [];
        var b = parsed.Parameters ?? [];
        if (prefix ? a.Length == 0 || a.Length >= b.Length : a.Length != b.Length)
        {
            return false;
        }

        for (var i = 0; i < a.Length; i++)
        {
            if (!TypeKey(a[i]).Equals(TypeKey(b[i]), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    // Reads a type even when the optional name immediately follows it.
    private static ReadOnlySpan<char> TypeKey(string parameter)
    {
        var type = ParameterNames.AviSynthTypeWord(parameter, includeRepeat: true);
        var word = type.Length > 0 && type[^1] is '*' or '+' ? type[..^1] : type;
        if (AviSynthTypes.IsTypeName(word))
        {
            return type;
        }

        var text = parameter.AsSpan().TrimStart();
        var end = 0;
        while (end < text.Length && !char.IsWhiteSpace(text[end]))
        {
            end++;
        }

        return text[..end];
    }

    // User headers can fill missing names in the corresponding native overload.
    private static bool HasNamedParameter(Symbol symbol) =>
        symbol.Parameters?.Any(static parameter => ParameterNames.OfAviSynth(parameter) is { } name &&
            !parameter.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)) == true;
}
