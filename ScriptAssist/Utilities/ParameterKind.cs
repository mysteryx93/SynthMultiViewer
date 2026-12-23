namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// How a parameter participates in positional vs keyword binding.
/// </summary>
internal enum ParameterKind
{
    Positional,
    Varargs,
    KeywordOnly,
    Separator,
    Kwargs
}
