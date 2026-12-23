namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Resolves <c>name=</c> inside a call to the enclosing parameter, not a same-named property.
/// </summary>
internal static class NamedArgumentHover
{
    /// <summary>
    /// Returns true when the identifier is a keyword argument. <paramref name="parameter"/> is the
    /// matching catalog string; a match-less <c>name=</c> still consumes the token.
    /// </summary>
    public static bool TryGet(string code, CaretPath path, string name, out string? parameter, CallWalk context)
    {
        parameter = null;
        var i = path.End;
        while (i < code.Length && char.IsWhiteSpace(code[i]))
        {
            i++;
        }

        if (i >= code.Length || code[i] != '=' || i + 1 < code.Length && code[i + 1] == '=')
        {
            return false;
        }

        if (context.Scan == null)
        {
            return context.Unclosed == '(';
        }

        foreach (var arguments in context.Scan.Arguments)
        {
            var slot = arguments.NamedSlot(name);
            if (arguments.Signature is { } signature && (uint)slot < (uint)signature.Slots.Length)
            {
                parameter = signature.Slots[slot].Text;
                return true;
            }
        }

        return true;
    }

    /// <summary>
    /// Shows a type over the name at the caret unless it only repeats that name.
    /// </summary>
    public static HoverInfo? TypeHover(string name, CaretPath path, string? type, StringComparison comparison) =>
        !type.HasValue() || type.Equals(name, comparison) ? null : new(type, path.Start, path.End - path.Start);
}
