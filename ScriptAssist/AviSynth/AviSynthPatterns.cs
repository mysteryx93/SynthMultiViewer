using System.Text.RegularExpressions;

namespace HanumanInstitute.ScriptAssist.AviSynth;

/// <summary>
/// Regular expressions for AviSynth buffer bindings.
/// </summary>
internal static partial class AviSynthPatterns
{
    [GeneratedRegex(@"\bfunction\s+([\p{L}_][\p{L}\p{N}_]*)\s*\(", RegexOptions.IgnoreCase)]
    public static partial Regex Functions();

    [GeneratedRegex(@"\bImport\s*\(\s*(?:""""""([\s\S]*?)""""""|""([^""]*)"")\s*\)", RegexOptions.IgnoreCase)]
    public static partial Regex Import();

    [GeneratedRegex(@"(?<=^|{)[^\S\r\n]*(?:(global)[^\S\r\n]+)?([\p{L}_][\p{L}\p{N}_\p{M}]*)[^\S\r\n]*=(?!=)([^}\r\n]*)",
        RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    public static partial Regex NameAssign();

    [GeneratedRegex(@"\s+")]
    public static partial Regex Whitespace();
}
