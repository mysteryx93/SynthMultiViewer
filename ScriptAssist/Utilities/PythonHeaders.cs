using static HanumanInstitute.ScriptAssist.VapourSynth.VapourSynthBindingTargets;

namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Shared recognition of Python <c>def</c> / <c>async def</c> headers.
/// </summary>
internal static class PythonHeaders
{
    /// <summary>
    /// Gets whether <paramref name="start"/> is a <c>def</c> or <c>async def</c> name prefix.
    /// </summary>
    public static bool StartsDef(string text, int start, int end)
    {
        var i = start;
        if (Keyword(text, i, end, "async"))
        {
            i = AfterKeyword(text, i, end, "async");
        }

        if (!Keyword(text, i, end, "def"))
        {
            return false;
        }

        i = AfterKeyword(text, i, end, "def");
        return i < end && BufferLexer.IsIdentifierStart(text[i]);
    }

    /// <summary>
    /// Gets whether <paramref name="start"/> is a <c>def</c> or <c>async def</c> header.
    /// </summary>
    public static bool IsDef(string text, int start, int end) =>
        TryDef(text, start, end, out _, out _, out _);

    /// <summary>
    /// Reads the header once for standalone declarations and editor scopes.
    /// Editor scopes can keep an unfinished parameter list for recovery.
    /// </summary>
    public static Header? Read(string clean, string quoted, StatementScanner.Span span,
        CancellationToken token)
    {
        if (!TryDef(quoted, span.Start, span.End, out var name, out var open, out var async))
        {
            return null;
        }

        var close = FunctionHeaders.Matching(clean, open, span.End, token);
        var listEnd = close < 0 ? span.End : close;
        var parameters = ParameterNames.Split(quoted[(open + 1)..listEnd]);
        var suite = close < 0 ? -1 : ExpressionParts.IndexOutsideBrackets(clean, ':', close + 1, span.End);
        var headerEnd = suite >= 0 ? suite + 1 : close >= 0 ? close + 1 : span.End;
        var annotation = async || close < 0 ? null : ReturnAnnotation(quoted, close + 1, suite < 0 ? span.End : suite);
        return new(name, parameters, headerEnd, annotation);
    }

    /// <summary>
    /// Describes a Python function through its suite delimiter.
    /// </summary>
    internal readonly record struct Header(string Name, string[] Parameters, int End, string? ReturnAnnotation);

    // Reads only the part of the header after an arrow and before the suite.
    private static string? ReturnAnnotation(string text, int start, int end)
    {
        var tail = text.AsSpan(start, end - start).Trim();
        return tail.StartsWith("->", StringComparison.Ordinal) ? tail[2..].Trim().ToString() : null;
    }

    // Reads a def or async def name and opening parenthesis.
    private static bool TryDef(string text, int start, int end, out string name, out int open, out bool async)
    {
        name = "";
        open = -1;
        async = false;
        var i = start;
        if (Keyword(text, i, end, "async"))
        {
            async = true;
            i = AfterKeyword(text, i, end, "async");
        }

        if (!Keyword(text, i, end, "def"))
        {
            return false;
        }

        i = AfterKeyword(text, i, end, "def");
        var length = BufferLexer.ReadIdentifier(text.AsSpan(i, end - i));
        if (length == 0)
        {
            return false;
        }

        var nameStart = i;
        i += length;
        SkipWs(text, ref i, end);
        if (i < end && text[i] == '[')
        {
            var close = FunctionHeaders.Matching(text, i, end);
            if (close < 0)
            {
                return false;
            }

            i = close + 1;
            SkipWs(text, ref i, end);
        }

        if (i >= end || text[i] != '(')
        {
            return false;
        }

        name = text.Substring(nameStart, length);
        open = i;
        return true;
    }
}
