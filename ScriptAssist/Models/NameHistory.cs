namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Records the writes of one scope in source order so a caret sees only those it has reached.
/// </summary>
internal class NameHistory
{
    private readonly Dictionary<string, List<NameWrite>> _writes = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets the recorded writes by name.
    /// </summary>
    public IReadOnlyDictionary<string, List<NameWrite>> Writes => _writes;

    /// <summary>
    /// Gets the offset from which every write is visible.
    /// </summary>
    public int LastOffset { get; private set; } = -1;

    /// <summary>
    /// Appends a write. Statements of one scope are bound in source order.
    /// </summary>
    public void Record(string name, NameWrite write)
    {
        if (!_writes.TryGetValue(name, out var writes))
        {
            _writes.Add(name, writes = new(1));
        }

        writes.Add(write);
        LastOffset = Math.Max(LastOffset, write.Offset);
    }

    /// <summary>
    /// Gets whether the scope writes the name anywhere.
    /// </summary>
    public bool Contains(string name) => _writes.ContainsKey(name);

    /// <summary>
    /// Gets the function that the document itself defines in the final write of a name, or null. Imported functions
    /// have no offset in the document.
    /// </summary>
    public Symbol? LastDefinition(string name) =>
        _writes[name][^1].Symbol is { Kind: SymbolKind.Function, Offset: not null } definition ? definition : null;

    /// <summary>
    /// Finds the last write in effect at the caret, or the one whose target contains it, without scanning previous
    /// rebindings.
    /// </summary>
    public NameWrite? At(string name, int caret)
    {
        if (!_writes.TryGetValue(name, out var writes))
        {
            return null;
        }

        var low = 0;
        var high = writes.Count;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (writes[middle].Offset <= caret)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        if (low < writes.Count && writes[low].Target is { } target && caret >= target.Start && caret <= target.End)
        {
            return writes[low];
        }

        return low == 0 ? null : writes[low - 1];
    }
}
