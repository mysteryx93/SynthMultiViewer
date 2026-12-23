namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Describes the retained size of a file-local parse for include eviction.
/// </summary>
internal abstract class IncludeEntry
{
    /// <summary>
    /// Gets the retained size estimate of this file's parsed data.
    /// </summary>
    public abstract long Bytes { get; }

    // Accounts for the symbol and its display signature.
    protected static long SymbolBytes(Symbol symbol)
    {
        var bytes = 32 + StringBytes(symbol.Name) + StringBytes(symbol.ReturnType);
        if (symbol.Parameters != null)
        {
            foreach (var parameter in symbol.Parameters)
            {
                bytes += StringBytes(parameter);
            }
        }

        return bytes;
    }

    // Estimates the size of an optional string.
    protected static long StringBytes(string? value) => (long)(value?.Length ?? 0) * sizeof(char);
}
