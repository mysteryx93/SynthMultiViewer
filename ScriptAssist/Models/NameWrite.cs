namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// One write of a name.
/// </summary>
/// <param name="Offset">The first caret offset that sees the write. An assignment takes effect after its value.</param>
/// <param name="Type">The value, when the name holds one.</param>
/// <param name="Remove">Whether the name stops holding a value.</param>
/// <param name="Symbol">The declaration, when the name is one.</param>
/// <param name="Target">The assigned name in the source, which already shows the new value.</param>
internal readonly record struct NameWrite(int Offset, TypeRef Type, bool Remove = false, Symbol? Symbol = null,
    (int Start, int End)? Target = null);
