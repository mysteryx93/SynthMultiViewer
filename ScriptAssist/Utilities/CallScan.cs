namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Resolved call plus internal argument-scan context.
/// </summary>
internal record CallScan(
    IReadOnlyList<Symbol> Overloads,
    int[] OverloadSlots,
    bool ImplicitClip,
    bool InNestedDelimiter,
    string CurrentArgument,
    string? Keyword,
    ArgumentMapping[] Arguments)
{
    /// <summary>
    /// Gets the consumer-facing insight.
    /// </summary>
    public CallInsight Insight => new(Overloads, OverloadSlots[0], ImplicitClip)
    {
        Keyword = Keyword,
        OverloadSlots = OverloadSlots
    };
}
