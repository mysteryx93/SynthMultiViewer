namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// The edits that write an explorer function into a document, applied as one undo step.
/// </summary>
/// <param name="Edits">The insertions in document order. Apply them from last to first.</param>
/// <param name="Caret">The caret offset after every edit: between the parentheses of a call.</param>
public record InsertionPlan(IReadOnlyList<TextInsertion> Edits, int Caret)
{
    /// <summary>
    /// Gets a token that is cancelled once a refresh or a new configuration replaces the catalog the plan was made
    /// from. Check it before applying the edits.
    /// </summary>
    public CancellationToken Invalidated { get; init; }

    /// <summary>
    /// Writes the function at the caret, after the import it needs.
    /// </summary>
    internal static InsertionPlan Create(BrowseFunction function, int caret, TextInsertion? import = null)
    {
        var text = function.InsertText;
        var call = new TextInsertion(caret, text);
        var end = caret + text.Length - (text.EndsWith("()", StringComparison.Ordinal) ? 1 : 0);
        return import == null ? new([call], end) : new([import, call], end + import.Text.Length);
    }
}
