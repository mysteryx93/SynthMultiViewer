namespace HanumanInstitute.ScriptAssist.AviSynth;

/// <summary>
/// Type identifiers used by the AviSynth profile.
/// </summary>
internal static class AviSynthTypes
{
    /// <summary>A video clip.</summary>
    public static TypeRef Clip { get; } = new("clip");

    /// <summary>An integer.</summary>
    public static TypeRef Int { get; } = new("int");

    /// <summary>A floating-point number.</summary>
    public static TypeRef Float { get; } = new("float");

    /// <summary>A boolean.</summary>
    public static TypeRef Bool { get; } = new("bool");

    /// <summary>A string.</summary>
    public static TypeRef String { get; } = new("string");

    /// <summary>
    /// Gets whether the name is a parameter type in a native or script signature.
    /// </summary>
    public static bool IsTypeName(string name) => IsTypeName(name.AsSpan());

    /// <summary>
    /// Checks a type word obtained directly from the signature text.
    /// </summary>
    internal static bool IsTypeName(ReadOnlySpan<char> name)
    {
        name = ScalarType(name);
        return IsClipCompatibleType(name) ||
            name.Equals("int", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("float", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("bool", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("string", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("func", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("function", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Gets whether the first parameter explicitly takes a clip or clip array.
    /// </summary>
    public static bool TakesClip(Symbol symbol) =>
        symbol.Parameters is { Length: > 0 } parameters &&
        ScalarType(ParameterNames.AviSynthTypeWord(parameters[0])).Equals("clip", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Gets whether a known first parameter can receive the clip in dot-call syntax.
    /// </summary>
    internal static bool AcceptsClip(Symbol symbol)
    {
        if (symbol.Parameters is not { Length: > 0 } parameters)
        {
            return false;
        }

        var first = parameters[0];
        var type = ParameterNames.AviSynthTypeWord(first);
        return IsClipCompatibleType(ScalarType(type)) ||
            !IsTypeName(type) && first.Trim().Equals(ParameterNames.OfAviSynth(first), StringComparison.OrdinalIgnoreCase);
    }

    // Recognizes native and script types that accept a clip as their first argument.
    private static bool IsClipCompatibleType(ReadOnlySpan<char> type) =>
        type.Equals("clip", StringComparison.OrdinalIgnoreCase) ||
        type.Equals("val", StringComparison.OrdinalIgnoreCase) ||
        type.Equals("array", StringComparison.OrdinalIgnoreCase) ||
        type.Equals("any", StringComparison.OrdinalIgnoreCase);

    // Matches both ordinary and non-empty AviSynth script array types.
    private static ReadOnlySpan<char> ScalarType(ReadOnlySpan<char> name) =>
        name.EndsWith("_array_nz", StringComparison.OrdinalIgnoreCase) ? name[..^9] :
        name.EndsWith("_array", StringComparison.OrdinalIgnoreCase) ? name[..^6] :
        name;
}
