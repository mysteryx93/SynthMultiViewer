namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Overloads for the enclosing call and the physical signature slot under the caret.
/// </summary>
/// <param name="Overloads">Candidate signatures for the call.</param>
/// <param name="ActiveParameter">
/// Zero-based index into an overload's <see cref="Symbol.Parameters"/> array. Separators such as
/// <c>*</c> and <c>/</c> occupy slots; the editor maps the current argument onto the displayed
/// overload and highlights that slot. Extra arguments past the last slot are not a parameter.
/// </param>
/// <param name="ImplicitClip">Whether the first clip/node argument is supplied by the receiver.</param>
public record CallInsight(IReadOnlyList<Symbol> Overloads, int ActiveParameter, bool ImplicitClip)
{
    internal string? Keyword { get; init; }

    /// <summary>
    /// Language-mapped physical slot for each overload, aligned with <see cref="Overloads"/>.
    /// </summary>
    internal int[]? OverloadSlots { get; init; }

    /// <summary>
    /// Physical parameter index for <paramref name="overloadIndex"/>, using language-aware mapping.
    /// </summary>
    public int GetActiveParameter(int overloadIndex)
    {
        if (OverloadSlots != null && (uint)overloadIndex < (uint)OverloadSlots.Length)
        {
            return OverloadSlots[overloadIndex];
        }

        if (Keyword == null && (uint)overloadIndex < (uint)Overloads.Count &&
            Overloads[overloadIndex].DeclaredParameters is { RepeatsLast: true } signature &&
            ActiveParameter >= signature.Slots.Length)
        {
            return signature.Slots.Length - 1;
        }

        return ActiveParameter;
    }

    /// <summary>
    /// Finds the first overload that accepts the current argument, or the first one.
    /// </summary>
    internal int FirstMatchingOverload()
    {
        for (var i = 0; i < Overloads.Count; i++)
        {
            if (Overloads[i].DeclaredParameters is not { } signature ||
                (uint)GetActiveParameter(i) < (uint)signature.Slots.Length)
            {
                return i;
            }
        }

        return 0;
    }
}
