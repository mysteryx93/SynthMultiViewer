using System.Runtime.CompilerServices;

namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// Interprets a signature's physical slots once for argument mapping and display.
/// </summary>
internal class ParameterSignature
{
    private static readonly ConditionalWeakTable<ILanguage, ConditionalWeakTable<string[], ParameterSignature>>
        LanguageSignatures = new();
    private static readonly ConditionalWeakTable<string[], ParameterSignature> DeclaredSignatures = new();

    // Parse the structural slots shared by the language and the presenter.
    private ParameterSignature(string[] parameters)
    {
        Slots = new Parameter[parameters.Length];
        var slash = Array.FindLastIndex(parameters, parameter => parameter.Trim() == "/");
        var keywordOnly = false;
        var ordinal = 0;
        var positional = 0;
        for (var i = 0; i < parameters.Length; i++)
        {
            var text = parameters[i];
            var kind = ParameterNames.Classify(text, ref keywordOnly);
            if (kind != ParameterKind.Separator)
            {
                ordinal++;
            }

            var position = kind == ParameterKind.Positional ? positional++ : -1;
            Slots[i] = new(text, null, kind, i, ordinal, position, i > slash);
        }

        RepeatsLast = parameters.Length > 0 && ParameterNames.IsAviSynthRepeating(parameters[^1]);
    }

    /// <summary>
    /// Gets the parameter description for an overload in the current language.
    /// </summary>
    public static ParameterSignature? For(Symbol symbol, ILanguage language)
    {
        if (symbol.Parameters == null)
        {
            return null;
        }

        var signatures = LanguageSignatures.GetOrCreateValue(language);
        return signatures.TryGetValue(symbol.Parameters, out var signature)
            ? signature
            : signatures.GetValue(symbol.Parameters, _ => new(symbol.DeclaredParameters!, language));
    }

    /// <summary>
    /// Describes a signature as it enters a catalog or is parsed from a header.
    /// </summary>
    public static ParameterSignature? Describe(string[]? parameters) => parameters == null
        ? null
        : DeclaredSignatures.GetValue(parameters, static rows => new(rows));

    // Apply the language profile's keyword spelling to the declared slots.
    private ParameterSignature(ParameterSignature declared, ILanguage language)
    {
        Slots = new Parameter[declared.Slots.Length];
        RepeatsLast = declared.RepeatsLast;
        for (var i = 0; i < Slots.Length; i++)
        {
            var slot = declared.Slots[i];
            Slots[i] = slot.Kind is ParameterKind.Positional or ParameterKind.KeywordOnly
                ? slot with { Name = language.ParameterName(slot.Text) }
                : slot;
        }
    }

    /// <summary>
    /// Gets the slots in physical signature order, including separators.
    /// </summary>
    public Parameter[] Slots { get; }

    /// <summary>
    /// Gets whether the final parameter repeats after its first physical slot.
    /// </summary>
    public bool RepeatsLast { get; }

    /// <summary>
    /// Describes one parameter's source text, name, and physical and display positions.
    /// </summary>
    internal readonly record struct Parameter(string Text, string? Name, ParameterKind Kind, int Slot, int Ordinal,
        int Positional, bool AllowsKeyword);
}
