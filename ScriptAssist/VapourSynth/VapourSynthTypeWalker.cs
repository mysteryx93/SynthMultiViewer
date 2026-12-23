namespace HanumanInstitute.ScriptAssist.VapourSynth;

/// <summary>
/// Types dotted, called, and indexed VapourSynth expressions.
/// </summary>
internal static class VapourSynthTypeWalker
{
    /// <summary>
    /// Types <paramref name="segments"/> left to right.
    /// </summary>
    public static TypeRef TypeOf(IReadOnlyList<PathSegment> segments, DocumentBindings bindings,
        VapourSynthCatalogIndex index)
    {
        if (segments.Count == 0)
        {
            return TypeRef.Root;
        }

        var current = ResolveName(segments[0].Name, bindings);
        current = ApplyUse(current, segments[0]);
        for (var i = 1; i < segments.Count; i++)
        {
            current = Step(current, segments[i], index, bindings);
        }

        return current;
    }

    /// <summary>
    /// Types a right-hand side, including clip copy through <c>+</c> and <c>*</c>.
    /// <paramref name="decided"/> reports a form that is known not to be a node, as opposed to
    /// a call or name that could not be resolved.
    /// </summary>
    public static TypeRef Infer(string expression, DocumentBindings bindings, VapourSynthCatalogIndex index,
        CancellationToken token, out bool decided)
    {
        var unwrapped = ExpressionParts.UnwrapParentheses(expression);
        // Parentheses around nothing are an empty tuple, unlike a value that is not written yet.
        decided = unwrapped.Length == 0 && expression.HasText() || ParameterNames.IsLambdaKeyword(unwrapped, 0) || IsCollection(unwrapped) ||
            ExpressionParts.IndexOutsideBrackets(unwrapped, ',') >= 0;
        if (decided)
        {
            return TypeRef.Unknown;
        }

        var literal = LiteralType(unwrapped);
        if (!literal.IsUnknown)
        {
            return literal;
        }

        if (TryConditional(unwrapped, out var left, out var right))
        {
            var whenTrue = InferPart(left, bindings, index, token);
            var whenFalse = InferPart(right, bindings, index, token);
            decided = !whenTrue.IsUnknown && !whenFalse.IsUnknown && whenTrue != whenFalse;
            return decided ? TypeRef.Unknown : whenTrue.IsUnknown ? whenFalse : whenTrue;
        }

        decided = IsComparison(unwrapped);
        if (decided)
        {
            return TypeRef.Unknown;
        }

        var parts = ExpressionParts.SplitAddMul(unwrapped);
        if (parts.Count == 1)
        {
            return InferPart(expression, bindings, index, token);
        }

        // Adding to a string or repeating it gives a string, whatever the other operand is.
        var result = TypeRef.Unknown;
        foreach (var part in parts)
        {
            if (part.Length == 0)
            {
                continue;
            }

            var type = InferPart(ExpressionParts.GroupOperand(expression, part), bindings, index, token);
            if (VapourSynthTypes.IsNode(type) || result.IsUnknown && type == VapourSynthTypes.String)
            {
                result = type;
            }
        }

        return result;
    }

    // Recognizes a list, dict, or set that is not indexed.
    private static bool IsCollection(string text) =>
        text.Length > 1 && (text[0] is '[' or '{') && FunctionHeaders.Matching(text, 0) == text.Length - 1;

    // Finds an operator whose result is a bool.
    private static bool IsComparison(string text) =>
        text.AsSpan().IndexOfAny('<', '>', '=') >= 0 && (ExpressionParts.IndexOutsideBrackets(text, '=') >= 0 ||
            ExpressionParts.IndexOutsideBrackets(text, '<') >= 0 || ExpressionParts.IndexOutsideBrackets(text, '>') >= 0) ||
        ExpressionParts.KeywordOutsideBrackets(text, "not") == 0 ||
        ExpressionParts.KeywordOutsideBrackets(text, "is") > 0 || ExpressionParts.KeywordOutsideBrackets(text, "in") > 0;

    private static TypeRef InferPart(string part, DocumentBindings bindings, VapourSynthCatalogIndex index,
        CancellationToken token)
    {
        var literal = LiteralType(part);
        if (!literal.IsUnknown)
        {
            return literal;
        }

        var segments = ExpressionReader.Parse(part, token: token);
        if (segments.Count == 0)
        {
            return TypeRef.Unknown;
        }

        var type = TypeOf(segments, bindings, index);
        return type.IsRoot ? TypeRef.Unknown : type;
    }

    // Recognizes the same literal forms for whole expressions and individual branches.
    private static TypeRef LiteralType(string part)
    {
        if (IsInteger(part))
        {
            return VapourSynthTypes.Int;
        }

        if (IsFloat(part))
        {
            return VapourSynthTypes.Float;
        }

        if (part is "True" or "False")
        {
            return VapourSynthTypes.Bool;
        }

        if (IsStringLiteral(part))
        {
            return VapourSynthTypes.String;
        }

        return TypeRef.Unknown;
    }

    private static bool IsInteger(string part)
    {
        if (part.Length == 0)
        {
            return false;
        }

        var i = part[0] == '-' ? 1 : 0;
        if (i >= part.Length)
        {
            return false;
        }

        while (i < part.Length)
        {
            if (!char.IsDigit(part[i]))
            {
                return false;
            }

            i++;
        }

        return true;
    }

    private static bool IsFloat(string part) =>
        part.IndexOf('.') >= 0 &&
        double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    // Accepts adjacent literals, which Python joins, and rejects operators between them.
    private static bool IsStringLiteral(string part)
    {
        var i = 0;
        while (i < part.Length && part[i] is '"' or '\'')
        {
            if (!StatementScanner.SkipStringLiteral(part, ref i, part.Length))
            {
                return false;
            }

            while (i < part.Length && char.IsWhiteSpace(part[i]))
            {
                i++;
            }
        }

        return i > 0 && i == part.Length;
    }

    private static TypeRef ResolveName(string name, DocumentBindings bindings)
    {
        if (bindings.TryName(name, out var typed))
        {
            return typed;
        }

        foreach (var symbol in bindings.SymbolsNamed(name))
        {
            if (symbol.Kind == SymbolKind.Function || symbol.Parameters != null)
            {
                return new TypeRef(symbol, false);
            }
        }

        return TypeRef.Unknown;
    }

    private static TypeRef Step(TypeRef current, PathSegment segment, VapourSynthCatalogIndex index,
        DocumentBindings bindings)
    {
        if (current.IsUnknown)
        {
            return TypeRef.Unknown;
        }
        if (segment.Kind == PathSegmentKind.Index)
        {
            if (segment.Name.Length > 0)
            {
                current = Step(current, new() { Name = segment.Name, Kind = PathSegmentKind.Name },
                    index, bindings);
            }

            return Index(current);
        }

        if (current == VapourSynthTypes.Module && segment.Name == "get_core")
        {
            return segment.Kind == PathSegmentKind.Call ? VapourSynthTypes.Core : TypeRef.Unknown;
        }

        var symbol = VapourSynthMembers.Find(current, segment.Name, bindings, index);
        if (symbol == null)
        {
            return TypeRef.Unknown;
        }

        if (symbol.Kind is SymbolKind.Namespace or SymbolKind.Enum)
        {
            if (segment.Kind == PathSegmentKind.Call)
            {
                return TypeRef.Unknown;
            }

            if (symbol.Kind == SymbolKind.Enum)
            {
                return ApplyMember(symbol, segment, VapourSynthTypes.IsBound(current));
            }

            if (current == VapourSynthTypes.Module && segment.Name == "core")
            {
                return VapourSynthTypes.Core;
            }

            if (current == VapourSynthTypes.Core)
            {
                return VapourSynthTypes.Plugin(segment.Name);
            }

            if (VapourSynthTypes.IsNode(current))
            {
                return VapourSynthTypes.Bound(segment.Name, current);
            }

            if (symbol.ReturnType is { Length: > 0 } id && id.StartsWith("py:", StringComparison.Ordinal))
            {
                return new(id);
            }
        }

        return ApplyMember(symbol, segment, VapourSynthTypes.IsBound(current));
    }

    private static TypeRef ApplyUse(TypeRef current, PathSegment segment)
    {
        if (segment.Kind == PathSegmentKind.Index)
        {
            return Index(current);
        }
        if (segment.Kind != PathSegmentKind.Call)
        {
            return current;
        }

        var snapshot = current.Callable;
        if (snapshot != null)
        {
            return ReturnOf(snapshot);
        }

        return TypeRef.Unknown;
    }

    private static bool TryConditional(string text, out string left, out string right)
    {
        left = "";
        right = "";
        var ifAt = ExpressionParts.KeywordOutsideBrackets(text, "if");
        if (ifAt < 0)
        {
            return false;
        }

        var elseAt = ExpressionParts.KeywordOutsideBrackets(text, "else", ifAt + 2);
        if (elseAt < 0)
        {
            return false;
        }

        left = text[..ifAt].Trim();
        right = text[(elseAt + 4)..].Trim();
        return left.Length > 0 && right.Length > 0;
    }

    private static TypeRef ReturnOf(Symbol symbol) => VapourSynthTypes.FromReturn(symbol.ReturnType);

    private static TypeRef ApplyMember(Symbol symbol, PathSegment segment, bool bound)
    {
        var nested = symbol.ReturnType != null
            ? VapourSynthTypes.ScriptOf(new(symbol.ReturnType))
            : null;
        if (nested != null)
        {
            return segment.Kind == PathSegmentKind.Call ? TypeRef.Unknown : VapourSynthTypes.Script(nested);
        }

        if (segment.Kind == PathSegmentKind.Call)
        {
            return symbol.Kind == SymbolKind.Function || symbol.Parameters != null
                ? ReturnOf(symbol)
                : TypeRef.Unknown;
        }

        if (symbol.Kind == SymbolKind.Function || symbol.Parameters != null)
        {
            return new TypeRef(symbol, bound);
        }

        return ReturnOf(symbol);
    }

    private static TypeRef Index(TypeRef current) =>
        VapourSynthTypes.IsNode(current) ? current : TypeRef.Unknown;
}
