namespace HanumanInstitute.ScriptAssist.Tests;

/// <summary>
/// Reads the parameter an insight selects, without the wording its presenter adds.
/// </summary>
internal static class CallInsightExtensions
{
    /// <summary>
    /// Gets the declared text of the selected parameter, or null when the argument has none.
    /// The first overload that accepts the argument is used unless one is given.
    /// </summary>
    public static string? SelectedParameter(this CallInsight insight, int? overload = null)
    {
        var selected = overload ?? insight.FirstMatchingOverload();
        var slots = insight.Overloads[selected].DeclaredParameters?.Slots ?? [];
        var index = insight.GetActiveParameter(selected);
        return (uint)index < (uint)slots.Length && slots[index].Kind != ParameterKind.Separator
            ? slots[index].Text : null;
    }
}
