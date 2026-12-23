namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Produces the native or mapped function catalog for one language.
/// </summary>
internal interface ISymbolSource
{
    /// <summary>
    /// Copies the current catalog into a list that no longer changes. May load plugins; the caller runs this off the UI thread.
    /// </summary>
    IReadOnlyList<Symbol> Enumerate();
}
