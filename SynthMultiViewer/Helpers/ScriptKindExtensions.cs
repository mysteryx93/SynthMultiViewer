namespace HanumanInstitute.SynthMultiViewer.Helpers;

/// <summary>
/// Maps the player's script engine to the language that assists its editor.
/// </summary>
public static class ScriptKindExtensions
{
    /// <summary>
    /// Gets the assistance language for a script engine.
    /// </summary>
    /// <param name="kind">The script engine.</param>
    public static ScriptLanguage ToLanguage(this ScriptKind kind) =>
        kind == ScriptKind.AviSynth ? ScriptLanguage.AviSynth : ScriptLanguage.VapourSynth;
}
