using static HanumanInstitute.ScriptAssist.VapourSynth.VapourSynthBindingTargets;

using static HanumanInstitute.ScriptAssist.VapourSynth.VapourSynthClassRanges;

namespace HanumanInstitute.ScriptAssist.VapourSynth;

/// <summary>
/// Links nested function scopes and maps each statement to its innermost scope.
/// </summary>
internal static class VapourSynthScopeLinks
{
    private static readonly string[] CompoundKeywords =
        ["if", "elif", "else", "for", "while", "try", "except", "finally", "with", "class", "async"];

    /// <summary>
    /// Locates Python function scopes and maps statements while linking their enclosing scopes.
    /// </summary>
    public static List<BindingScope> FunctionScopes(string clean, string quoted,
        IReadOnlyList<StatementScanner.Span> statements, CancellationToken token, out BindingScope?[] innerAt)
    {
        var scopes = new List<BindingScope>();
        var active = new Stack<BindingScope>();
        innerAt = new BindingScope?[statements.Count];
        for (var i = 0; i < statements.Count; i++)
        {
            var span = statements[i];
            token.ThrowIfCancellationRequested();
            while (active.TryPeek(out var enclosing) && enclosing.End < span.Start)
            {
                active.Pop();
            }

            active.TryPeek(out var parent);
            if (PythonHeaders.Read(clean, quoted, span, token) is not { } header)
            {
                innerAt[i] = parent;
                continue;
            }

            var headerEnd = header.End;
            var end = ReadBlock(clean, statements, i, headerEnd).End;
            if (headerEnd > end)
            {
                headerEnd = end;
            }

            var scope = new BindingScope
            {
                Start = span.Start,
                End = end,
                Name = header.Name,
                HeaderEnd = headerEnd,
                ReturnAnnotation = header.ReturnAnnotation,
                Names = new Dictionary<string, TypeRef>(StringComparer.Ordinal),
                Parameters = header.Parameters,
                Symbols = new SymbolList(),
                History = new(),
                Enclosing = parent
            };
            scopes.Add(scope);
            active.Push(scope);
            innerAt[i] = scope;
        }

        return scopes;
    }

    /// <summary>
    /// Finds the statements that always run in their scope: at its base indentation, and not in the suite of a
    /// compound statement on the same line.
    /// </summary>
    public static bool[] Unconditional(string clean, IReadOnlyList<StatementScanner.Span> statements,
        BindingScope?[] innerAt)
    {
        var definite = new bool[statements.Count];
        var indents = new Dictionary<BindingScope, int>();
        for (var i = 0; i < statements.Count; i++)
        {
            var span = statements[i];
            var inner = innerAt[i];
            if (inner?.Start == span.Start)
            {
                continue;
            }

            if (i > 0 && clean.AsSpan(statements[i - 1].End, span.Start - statements[i - 1].End).IndexOfAny('\n', '\r') < 0)
            {
                definite[i] = definite[i - 1];
                continue;
            }

            var indent = span.Start - (clean.AsSpan(0, span.Start).LastIndexOfAny('\n', '\r') + 1);
            var expected = 0;
            if (inner != null && !indents.TryGetValue(inner, out expected))
            {
                indents.Add(inner, expected = indent);
            }

            definite[i] = indent == expected && !CompoundKeywords.Any(word => Keyword(clean, span.Start, span.End, word));
        }

        return definite;
    }
}
