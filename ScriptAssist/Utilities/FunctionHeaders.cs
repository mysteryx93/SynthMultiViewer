namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Finds the delimiter that closes a function header or body.
/// </summary>
internal static class FunctionHeaders
{
    /// <summary>
    /// Returns the index of the delimiter matching the one at <paramref name="open"/>, or -1.
    /// Other delimiters are ignored, and quoted text is skipped outside braces.
    /// Search stops before <paramref name="limit"/> when it is non-negative.
    /// </summary>
    public static int Matching(string text, int open, int limit = -1, CancellationToken token = default)
    {
        var opener = text[open];
        var closer = opener switch { '(' => ')', '[' => ']', _ => '}' };
        var depth = 1;
        var quote = '\0';
        var end = limit < 0 || limit > text.Length ? text.Length : limit;
        for (var i = open + 1; i < end; i++)
        {
            if ((i & 4095) == 0)
            {
                token.ThrowIfCancellationRequested();
            }

            var c = text[i];
            if (quote != '\0')
            {
                quote = c == quote ? '\0' : quote;
            }
            else if (c is '"' or '\'' && opener != '{')
            {
                quote = c;
            }
            else if (c == opener)
            {
                depth++;
            }
            else if (c == closer && --depth == 0)
            {
                return i;
            }
        }

        return -1;
    }
}
