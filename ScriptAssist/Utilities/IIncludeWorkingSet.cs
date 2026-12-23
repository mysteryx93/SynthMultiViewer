namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// The files one bind has read, which the document keeps once its snapshot is accepted.
/// </summary>
internal interface IIncludeWorkingSet
{
    /// <summary>
    /// Keeps the files in the shared cache for as long as the document is retained.
    /// </summary>
    void Retain(string? documentPath);
}
