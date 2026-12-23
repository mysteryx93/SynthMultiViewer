namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Text to write at an offset of the original document.
/// </summary>
/// <param name="Offset">The offset before any other edit of the same plan is applied.</param>
/// <param name="Text">The text to insert.</param>
public record TextInsertion(int Offset, string Text);
