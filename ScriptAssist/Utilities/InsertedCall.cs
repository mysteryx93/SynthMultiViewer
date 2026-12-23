namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Reads the expression that an explorer insertion becomes part of.
/// </summary>
internal static class InsertedCall
{
    /// <summary>
    /// Gets the callee in the edited document, including any receiver before the inserted text, or null when the
    /// text is not executable or joins an identifier next to it.
    /// </summary>
    public static IReadOnlyList<PathSegment>? Read(PreparedDocument document, string inserted, int offset,
        ILanguage language, CancellationToken token)
    {
        var code = document.Masked.Code;
        if (offset > 0 && BufferLexer.IsIdentifier(code[offset - 1]))
        {
            return null;
        }

        var arguments = inserted.IndexOf('(');
        var end = offset + (arguments < 0 ? inserted.Length : arguments);
        var path = ExpressionReader.Read(code, end, language, token, document.Joins);
        // Comments and strings are masked, so an insertion there leaves no name.
        return path.End == end && path.Typed.Length > 0 ? [..path.Segments, new() { Name = path.Typed, Kind = PathSegmentKind.Name }] : null;
    }
}
