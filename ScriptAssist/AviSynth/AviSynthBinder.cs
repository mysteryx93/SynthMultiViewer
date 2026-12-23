using System.Text.RegularExpressions;

namespace HanumanInstitute.ScriptAssist.AviSynth;

/// <summary>
/// Collects assignments, <c>last</c>, and buffer-declared functions.
/// </summary>
internal static class AviSynthBinder
{
    /// <summary>
    /// Script-level last-assignment-wins. Function parameters and inner assignments stay in their scope.
    /// </summary>
    public static DocumentBindings Bind(PreparedDocument prepared, LexerOptions lexer,
        CancellationToken token, string? documentPath = null, IIncludeSource? read = null,
        IncludeCache<AviSynthInclude>? includes = null)
    {
        var joined = prepared.Masked.Code;
        var names = new Dictionary<string, TypeRef>(StringComparer.OrdinalIgnoreCase)
        {
            ["last"] = AviSynthTypes.Clip
        };
        var spans = AviSynthFunctions.Spans(joined, prepared.Quoted, token);
        var buffer = new List<Symbol>(spans.Count);
        foreach (var span in spans)
        {
            buffer.Add(span.Symbol with { Offset = span.Start });
        }

        var imports = AviSynthFunctions.AddImports(
            AviSynthFunctions.ImportSpecifiers(joined, prepared.Quoted, token), documentPath, read, buffer,
            new(StringComparer.Ordinal), lexer, token, includes);
        var scopes = FunctionScopes(joined, spans);
        var n = 0;
        foreach (Match match in AviSynthPatterns.NameAssign().Matches(joined))
        {
            if ((n++ & 63) == 0)
            {
                token.ThrowIfCancellationRequested();
            }

            var name = match.Groups[2].Value;
            var scope = BindingVisibility.InnermostAt(scopes, match.Index);
            var rhs = prepared.Quoted.Substring(match.Groups[3].Index, match.Groups[3].Length).Trim();
            var type = Infer(rhs, new BindingVisibility(names, [], scope), token);
            Write(match.Groups[1].Success || scope == null ? names : (Dictionary<string, TypeRef>)scope.Names, name, type);
        }

        names.Remove("");
        return new()
        {
            Names = names,
            BufferSymbols = buffer,
            Scopes = scopes,
            ImportReadsDeferred = imports?.ReadLimitReached == true,
            Includes = imports
        };
    }

    // Records a value. Scripts read last as the clip they are building, so nothing else replaces it.
    private static void Write(Dictionary<string, TypeRef> names, string name, TypeRef type)
    {
        if (!name.Equals("last", StringComparison.OrdinalIgnoreCase))
        {
            names[name] = type;
        }
    }

    private static List<BindingScope> FunctionScopes(string joined, IReadOnlyList<AviSynthFunctionSpan> spans)
    {
        var scopes = new List<BindingScope>(spans.Count);
        for (var i = 0; i < spans.Count; i++)
        {
            var span = spans[i];
            var brace = span.ParenClose + 1;
            while (brace < joined.Length && char.IsWhiteSpace(joined[brace]))
            {
                brace++;
            }

            var hasBody = brace < joined.Length && joined[brace] == '{';
            var headerEnd = hasBody ? brace : span.ParenClose + 1;
            var closed = hasBody ? FunctionHeaders.Matching(joined, brace) : -1;
            var end = closed >= 0
                ? closed
                : i + 1 < spans.Count
                    ? spans[i + 1].Start - 1
                    : joined.Length;
            if (headerEnd > end)
            {
                headerEnd = end;
            }
            var names = new Dictionary<string, TypeRef>(StringComparer.OrdinalIgnoreCase);
            BindParameters(span.Symbol, names);
            scopes.Add(new()
            {
                Start = span.Start,
                End = end,
                Name = span.Symbol.Name,
                HeaderEnd = headerEnd,
                Names = names
            });
        }

        return scopes;
    }

    private static void BindParameters(Symbol symbol, Dictionary<string, TypeRef> names)
    {
        if (symbol.Parameters == null)
        {
            return;
        }

        foreach (var parameter in symbol.Parameters)
        {
            var name = ParameterNames.OfAviSynth(parameter);
            if (name == null)
            {
                continue;
            }

            var type = ParameterType(parameter);
            if (type != null)
            {
                Write(names, name, type.Value);
            }
        }
    }

    // Binds scalar parameter types that affect hover and clip completion.
    private static TypeRef? ParameterType(string parameter) => ParameterNames.AviSynthType(parameter)?.ToLowerInvariant() switch
    {
        "clip" => AviSynthTypes.Clip,
        "int" => AviSynthTypes.Int,
        "float" => AviSynthTypes.Float,
        "bool" => AviSynthTypes.Bool,
        "string" => AviSynthTypes.String,
        _ => null
    };

    private static readonly AviSynthLanguage Profile = new();
    private const int MaxInferDepth = 48;
    private const int MaxInferWork = 250_000;

    /// <summary>
    /// Types an AviSynth expression, including grouping, literals, and clip copies.
    /// </summary>
    internal static TypeRef Infer(string expression, BindingVisibility names, CancellationToken token) =>
        InferCore(expression, names, 0, 0, token);

    // Infers a value under the depth and expression-work limits.
    private static TypeRef InferCore(string expression, BindingVisibility names, int depth, int work, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        work += Math.Max(1, expression.Length);
        if (depth > MaxInferDepth || work > MaxInferWork)
        {
            return TypeRef.Unknown;
        }

        var trimmed = ExpressionParts.UnwrapParentheses(expression, stringEscapes: false);
        if (trimmed.StartsWith("Default(", StringComparison.OrdinalIgnoreCase) && trimmed.EndsWith(')'))
        {
            var inner = trimmed[8..^1];
            var args = ParameterNames.Split(inner, python: false);
            if (args.Length > 0)
            {
                var first = InferCore(args[0], names, depth + 1, work, token);
                if (!first.IsUnknown)
                {
                    return first;
                }

                if (args.Length > 1)
                {
                    return InferCore(args[1], names, depth + 1, work, token);
                }
            }
        }

        var question = ExpressionParts.IndexOutsideBrackets(trimmed, '?', stringEscapes: false);
        if (question >= 0)
        {
            var rest = trimmed[(question + 1)..];
            var colon = ExpressionParts.IndexOutsideBrackets(rest, ':', stringEscapes: false);
            if (colon >= 0)
            {
                var whenTrue = InferCore(rest[..colon].Trim(), names, depth + 1, work, token);
                var whenFalse = InferCore(rest[(colon + 1)..].Trim(), names, depth + 1, work, token);
                if (whenTrue == AviSynthTypes.Clip || whenFalse == AviSynthTypes.Clip)
                {
                    return AviSynthTypes.Clip;
                }

                if (!whenTrue.IsUnknown && whenTrue == whenFalse)
                {
                    return whenTrue;
                }

                return whenFalse.IsUnknown ? whenTrue : whenFalse;
            }
        }

        var parts = ExpressionParts.SplitAddMul(trimmed, stringEscapes: false);
        if (parts.Count == 1)
        {
            return InferPart(trimmed, names);
        }

        var clip = TypeRef.Unknown;
        TypeRef? numeric = null;
        foreach (var part in parts)
        {
            if (part.Length == 0)
            {
                continue;
            }

            var next = InferPart(ExpressionParts.GroupOperand(expression, part, stringEscapes: false), names);
            if (next == AviSynthTypes.Clip)
            {
                clip = next;
                continue;
            }

            numeric = CombineNumber(numeric, next);
        }

        if (!clip.IsUnknown)
        {
            return clip;
        }

        return numeric ?? TypeRef.Unknown;
    }

    private static TypeRef CombineNumber(TypeRef? left, TypeRef right)
    {
        if (left == null)
        {
            return right;
        }

        if (left.Value.IsUnknown || right.IsUnknown)
        {
            return TypeRef.Unknown;
        }

        if (IsNumber(left.Value) && IsNumber(right))
        {
            return left.Value == AviSynthTypes.Float || right == AviSynthTypes.Float
                ? AviSynthTypes.Float
                : AviSynthTypes.Int;
        }

        return left.Value == right ? left.Value : TypeRef.Unknown;
    }

    private static bool IsNumber(TypeRef type) =>
        type == AviSynthTypes.Int || type == AviSynthTypes.Float;

    // Resolves a literal or expression path through the active scopes.
    private static TypeRef InferPart(string part, BindingVisibility names)
    {
        part = ExpressionParts.UnwrapParentheses(part, stringEscapes: false);
        var literal = LiteralType(part);
        if (!literal.IsUnknown)
        {
            return literal;
        }

        var segments = ExpressionReader.Parse(part, Profile);
        if (segments.Count == 0)
        {
            return TypeRef.Unknown;
        }

        return AviSynthTypeWalker.TypeOf(segments, names);
    }

    private static TypeRef LiteralType(string text)
    {
        if (text.Length >= 2 && text[0] is '"' or '\'')
        {
            return AviSynthTypes.String;
        }

        if (text.Equals("true", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("false", StringComparison.OrdinalIgnoreCase))
        {
            return AviSynthTypes.Bool;
        }

        var i = 0;
        if (text.Length > 0 && text[0] is '+' or '-')
        {
            i++;
        }

        var digits = false;
        var dot = false;
        for (; i < text.Length; i++)
        {
            if (char.IsDigit(text[i]))
            {
                digits = true;
                continue;
            }

            if (text[i] == '.' && !dot)
            {
                dot = true;
                continue;
            }

            return TypeRef.Unknown;
        }

        if (!digits)
        {
            return TypeRef.Unknown;
        }

        return dot ? AviSynthTypes.Float : AviSynthTypes.Int;
    }
}
