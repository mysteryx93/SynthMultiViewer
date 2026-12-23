namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Splits an expression on top-level <c>+</c> and <c>*</c> outside brackets.
/// </summary>
internal static class ExpressionParts
{
    /// <summary>
    /// Returns trimmed operands of a clip-copy expression.
    /// </summary>
    public static IReadOnlyList<string> SplitAddMul(string expression, bool stringEscapes = true)
    {
        var parts = new List<string>();
        var start = 0;
        var depth = 0;
        for (var i = 0; i < expression.Length; i++)
        {
            if (AtSurface(expression, ref i, expression.Length, ref depth, stringEscapes) &&
                expression[i] is '+' or '*')
            {
                parts.Add(expression[start..i].Trim());
                start = i + 1;
            }
        }

        parts.Add(expression[start..].Trim());
        return parts;
    }

    /// <summary>
    /// Returns the first <paramref name="symbol"/> not inside <c>()</c>, <c>[]</c>, or <c>{}</c>, or -1.
    /// </summary>
    public static int IndexOutsideBrackets(string expression, char symbol, bool stringEscapes = true) =>
        IndexOutsideBrackets(expression, symbol, 0, expression.Length, stringEscapes);

    /// <summary>
    /// Finds a top-level separator in a bounded expression span.
    /// </summary>
    public static int IndexOutsideBrackets(string expression, char symbol, int start, int end, bool stringEscapes = true)
    {
        var depth = 0;
        for (var i = start; i < end; i++)
        {
            if (AtSurface(expression, ref i, end, ref depth, stringEscapes) && expression[i] == symbol)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Finds an assignment equals outside nested expressions and literals.
    /// </summary>
    public static int AssignmentEquals(string expression, int start, int end, bool stringEscapes = true)
    {
        var depth = 0;
        var text = expression.AsSpan(start, end - start);
        for (var i = start; i < end; i++)
        {
            if (AtSurface(expression, ref i, end, ref depth, stringEscapes) &&
                expression[i] == '=' && ParameterNames.IsKeywordAssign(text, i - start))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Finds a Python keyword outside grouped operands and string literals.
    /// </summary>
    public static int KeywordOutsideBrackets(string expression, string word, int start = 0)
    {
        var depth = 0;
        for (var i = start; i + word.Length <= expression.Length; i++)
        {
            if (AtSurface(expression, ref i, expression.Length, ref depth, stringEscapes: true) &&
                expression.AsSpan(i).StartsWith(word, StringComparison.Ordinal) &&
                (i == 0 || !BufferLexer.IsIdentifier(expression[i - 1])) &&
                (i + word.Length == expression.Length || !BufferLexer.IsIdentifier(expression[i + word.Length])))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Gets whether matching outer parentheses wrap <paramref name="expression"/>.
    /// </summary>
    public static bool IsGrouped(string expression, bool stringEscapes = true)
    {
        var trimmed = expression.Trim();
        return trimmed.Length >= 2 && trimmed[0] == '(' &&
            UnwrapParentheses(trimmed, stringEscapes) != trimmed;
    }

    /// <summary>
    /// Re-wraps an operand so continuation context from the original grouping is preserved.
    /// </summary>
    public static string GroupOperand(string expression, string part, bool stringEscapes = true) =>
        IsGrouped(expression, stringEscapes) ? "(" + part + ")" : part;

    /// <summary>
    /// Strips matching outer parentheses so <c>(cond ? a : b)</c> is a ternary.
    /// </summary>
    public static string UnwrapParentheses(string expression, bool stringEscapes = true) =>
        UnwrapSpan(expression, stringEscapes).Text;

    /// <summary>
    /// Strips matching outer parentheses and returns the inner text plus its offset in
    /// <paramref name="expression"/> so continuation context can keep the grouping.
    /// </summary>
    public static (string Text, int Offset) UnwrapSpan(string expression, bool stringEscapes = true)
    {
        var start = 0;
        var end = expression.Length;
        Trim(expression, ref start, ref end);
        const int maxUnwrap = 48;
        var unwraps = 0;
        while (end - start >= 2 && unwraps < maxUnwrap &&
            IsParenthesized(expression, start, end, stringEscapes))
        {
            unwraps++;
            start++;
            end--;
            Trim(expression, ref start, ref end);
        }

        return (expression[start..end], start);
    }

    private static void Trim(string expression, ref int start, ref int end)
    {
        while (start < end && char.IsWhiteSpace(expression[start]))
        {
            start++;
        }

        while (end > start && char.IsWhiteSpace(expression[end - 1]))
        {
            end--;
        }
    }

    internal static bool IsParenthesized(string expression, int start, int end, bool stringEscapes = true)
    {
        if (end - start < 2 || expression[start] != '(' || expression[end - 1] != ')')
        {
            return false;
        }

        var depth = 0;
        for (var i = start; i < end; i++)
        {
            AtSurface(expression, ref i, end, ref depth, stringEscapes);
            if (depth == 0)
            {
                return i == end - 1;
            }
        }

        return false;
    }

    // Advances over literals and tracks bracket depth before callers match a separator.
    private static bool AtSurface(string text, ref int i, int end, ref int depth, bool stringEscapes)
    {
        switch (text[i])
        {
            case '"' or '\'':
                StatementScanner.SkipStringLiteral(text, ref i, end, stringEscapes, doubledQuotes: !stringEscapes);
                i--;
                return false;
            case '(' or '[' or '{':
                depth++;
                return false;
            case ')' or ']' or '}' when depth > 0:
                depth--;
                return false;
            default:
                return depth == 0;
        }
    }
}
