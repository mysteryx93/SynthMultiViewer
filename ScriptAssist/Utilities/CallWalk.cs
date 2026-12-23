namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Delimiter walk plus an optional resolved call.
/// </summary>
internal readonly record struct CallWalk(CallScan? Scan, char? Unclosed);
