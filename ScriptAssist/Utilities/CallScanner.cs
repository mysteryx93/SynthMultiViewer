namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Finds the innermost unclosed call and its comma index.
/// </summary>
internal static class CallScanner
{
    /// <summary>
    /// Walks delimiters once and returns both the resolved call and the innermost unclosed delimiter.
    /// </summary>
    public static CallWalk Walk(string code, ILanguage language, DocumentBindings bindings,
        IReadOnlyList<Symbol> catalog, CancellationToken token, string? source = null, int caret = -1,
        bool[]? joins = null)
    {
        if (caret < 0 || caret > code.Length)
        {
            caret = code.Length;
        }

        var comparer = language.Comparison == StringComparison.OrdinalIgnoreCase
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
        joins ??= StatementScanner.Joins(code, language, token);
        var stack = new Stack<CallFrame>();
        // Continuation flags place the start after any declaration recovery boundary.
        var from = StatementScanner.StatementStart(code, joins, caret);
        for (var i = from; i < caret; i++)
        {
            if ((i & 4095) == 0)
            {
                token.ThrowIfCancellationRequested();
            }

            var c = code[i];
            if (language.Lexer.Lambdas && ParameterNames.IsLambdaKeyword(code, i))
            {
                i = ParameterNames.SkipLambdaHeader(code, i, caret);
                continue;
            }

            if (c is '(' or '[' or '{')
            {
                stack.Push(new(c, i, i + 1, comparer));
            }
            else if (c is ')' or ']' or '}')
            {
                CloseFrame(stack, c);
            }
            else if (c == ',' && stack.Count > 0)
            {
                stack.Peek().Comma(i);
            }
            else if (c == '=' && stack.Count > 0 && ParameterNames.IsKeywordAssign(code, i))
            {
                stack.Peek().Keyword(code, i);
            }
        }

        var unclosed = stack.Count == 0 ? (char?)null : stack.Peek().Delimiter;
        var nested = false;
        foreach (var frame in stack)
        {
            if (frame.Delimiter != '(')
            {
                nested = true;
                continue;
            }

            var callee = ExpressionReader.Callee(code, frame.Offset, language, token, joins);
            if (callee.Count == 0)
            {
                nested = true;
                continue;
            }

            var resolved = language.ResolveCall(callee, bindings, catalog);
            if (resolved is { Overloads.Count: > 0 })
            {
                var text = source ?? code;
                var current = text[frame.ArgumentStart..caret];
                var first = text[(frame.Offset + 1)..(frame.FirstArgumentEnd ?? caret)].Trim();
                var keyword = frame.CurrentKeyword;
                var slots = new int[resolved.Overloads.Count];
                var arguments = new ArgumentMapping[slots.Length];
                for (var i = 0; i < slots.Length; i++)
                {
                    var overload = resolved.Overloads[i];
                    var skip = language.OmitsFirstClip(resolved, overload, first, bindings, token);
                    arguments[i] = new(ParameterSignature.For(overload, language), skip ? 1 : 0, frame.Positional,
                        frame.UsedNames, language.Comparison, overload.Name.StartsWith("core.", StringComparison.Ordinal));
                    slots[i] = arguments[i].ActiveSlot(keyword);
                }

                return new(new(resolved.Overloads, slots, resolved.ImplicitReceiver, nested, current,
                    keyword, arguments), unclosed);
            }

            if (callee[^1].Name.Length > 0)
            {
                return new(null, unclosed);
            }

            nested = true;
        }

        return new(null, unclosed);
    }

    private static void CloseFrame(Stack<CallFrame> stack, char close)
    {
        var open = StatementScanner.Opening(close);
        while (stack.Count > 0 && stack.Peek().Delimiter != open)
        {
            stack.Pop();
        }

        if (stack.Count > 0)
        {
            stack.Pop();
        }
    }

    private class CallFrame(char delimiter, int offset, int argumentStart, StringComparer comparer)
    {
        public char Delimiter { get; } = delimiter;
        public int Offset { get; } = offset;
        public int ArgumentStart { get; private set; } = argumentStart;
        public int Positional { get; private set; }
        public HashSet<string> UsedNames { get; } = new(comparer);
        public int? FirstArgumentEnd { get; private set; }
        public string? CurrentKeyword { get; private set; }

        public void Comma(int offset)
        {
            FirstArgumentEnd ??= offset;
            if (CurrentKeyword == null)
            {
                Positional++;
            }

            ArgumentStart = offset + 1;
            CurrentKeyword = null;
        }

        public void Keyword(string code, int equals)
        {
            if (Delimiter != '(' || CurrentKeyword != null)
            {
                return;
            }

            if (equals < ArgumentStart || equals > code.Length)
            {
                return;
            }

            var name = code.AsSpan(ArgumentStart, equals - ArgumentStart).Trim();
            if (!BufferLexer.IsIdentifierToken(name))
            {
                return;
            }

            CurrentKeyword = name.ToString();
            UsedNames.Add(CurrentKeyword);
        }
    }
}
