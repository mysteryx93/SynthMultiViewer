namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Maps written arguments onto one overload after resolving its implicit receiver.
/// </summary>
internal readonly record struct ArgumentMapping(ParameterSignature? Signature, int Skip, int Positional,
    IReadOnlySet<string> UsedNames, StringComparison Comparison, bool NativeAlias)
{
    /// <summary>
    /// Gets the active physical slot for the current positional or named argument.
    /// </summary>
    public int ActiveSlot(string? keyword) => Signature == null ? Positional + Skip :
        keyword != null ? NamedSlot(keyword) :
        PositionalSlot();

    /// <summary>
    /// Gets the physical slot for a keyword, including a catch-all keyword parameter.
    /// </summary>
    public int NamedSlot(string name)
    {
        if (Signature == null)
        {
            return -1;
        }

        var fallback = Signature.Slots.Length;
        foreach (var parameter in Signature.Slots)
        {
            if (parameter.Kind == ParameterKind.Kwargs)
            {
                fallback = parameter.Slot;
            }

            if (parameter.AllowsKeyword && parameter.Name != null &&
                ParameterNames.ArgumentEquals(parameter.Name, name, Comparison, NativeAlias))
            {
                return HasPositionalValue(parameter) ? Signature.Slots.Length : parameter.Slot;
            }
        }

        return fallback;
    }

    /// <summary>
    /// Gets keyword-capable slots that have not been supplied by the receiver or a written argument.
    /// </summary>
    public IEnumerable<ParameterSignature.Parameter> AvailableKeywords()
    {
        if (Signature == null)
        {
            yield break;
        }

        foreach (var parameter in Signature.Slots)
        {
            if (parameter.Name != null && parameter.AllowsKeyword &&
                !HasPositionalValue(parameter) && !IsUsed(parameter.Name))
            {
                yield return parameter;
            }
        }
    }

    // The implicit receiver and written positional arguments both occupy positional slots.
    private bool HasPositionalValue(ParameterSignature.Parameter parameter) =>
        parameter.Positional >= 0 && parameter.Positional < Skip + Positional;

    // Give positional arguments physical slots while respecting variadic and supplied keywords.
    private int PositionalSlot()
    {
        var seen = 0;
        var varargs = -1;
        foreach (var parameter in Signature!.Slots)
        {
            if (parameter.Kind == ParameterKind.Varargs)
            {
                varargs = parameter.Slot;
                continue;
            }

            if (parameter.Kind is ParameterKind.Separator or ParameterKind.Kwargs ||
                parameter.Kind == ParameterKind.KeywordOnly && varargs >= 0 ||
                parameter.Name != null && IsUsed(parameter.Name))
            {
                continue;
            }

            if (seen++ == Positional + Skip)
            {
                return parameter.Slot;
            }
        }

        return varargs >= 0 ? varargs :
            Signature.RepeatsLast ? Signature.Slots.Length - 1 :
            Signature.Slots.Length;
    }

    // Match native aliases using the same rule for slot mapping and keyword availability.
    private bool IsUsed(string name)
    {
        if (UsedNames.Contains(name))
        {
            return true;
        }

        if (NativeAlias)
        {
            foreach (var written in UsedNames)
            {
                if (ParameterNames.ArgumentEquals(name, written, Comparison, nativeAlias: true))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
