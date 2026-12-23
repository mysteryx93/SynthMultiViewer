namespace HanumanInstitute.ScriptAssist.AviSynth;

/// <summary>
/// A parsed <c>function</c> header and the offset of its closing <c>)</c>.
/// </summary>
internal readonly record struct AviSynthFunctionSpan(Symbol Symbol, int Start, int ParenClose);
