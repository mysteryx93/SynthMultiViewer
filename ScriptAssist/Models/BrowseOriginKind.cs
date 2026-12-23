namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Tells where the function of an explorer row is declared.
/// </summary>
internal enum BrowseOriginKind
{
    /// <summary>
    /// The catalog, which every script can call.
    /// </summary>
    Native,

    /// <summary>
    /// The browsed document or a script it includes.
    /// </summary>
    Document,

    /// <summary>
    /// A script module that is reached through its name.
    /// </summary>
    Module
}
