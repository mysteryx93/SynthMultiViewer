using System.Collections.Immutable;
using static HanumanInstitute.ScriptAssist.VapourSynth.VapourSynthBindingTargets;

namespace HanumanInstitute.ScriptAssist.VapourSynth;

/// <summary>
/// A Python import statement with its source specifiers and bound names.
/// </summary>
internal record PythonImport(string? From, ImmutableArray<PythonImport.Name> Names)
{
    /// <summary>
    /// One import item and the local name it binds.
    /// </summary>
    internal readonly record struct Name(string Source, string Alias, bool ExplicitAlias);

    /// <summary>
    /// Reads import syntax from a statement whose comments have been masked or excluded.
    /// </summary>
    public static PythonImport? Read(string text, int start, int end)
    {
        if (Keyword(text, start, end, "import"))
        {
            return new(null, ReadNames(text[AfterKeyword(text, start, end, "import")..end], from: false));
        }

        if (!Keyword(text, start, end, "from"))
        {
            return null;
        }

        var i = AfterKeyword(text, start, end, "from");
        var specStart = i;
        while (i < end && (text[i] == '.' || BufferLexer.IsIdentifier(text[i])))
        {
            i++;
        }

        var imported = text[specStart..i];
        SkipWs(text, ref i, end);
        if (!Keyword(text, i, end, "import"))
        {
            return null;
        }

        var list = text[AfterKeyword(text, i, end, "import")..end].Trim();
        var close = list.StartsWith('(') ? list.LastIndexOf(')') : -1;
        if (close > 0)
        {
            list = list[1..close];
        }

        return new(imported, ReadNames(list, from: true));
    }

    // Reads both ordinary and from-import alias lists.
    private static ImmutableArray<Name> ReadNames(string list, bool from)
    {
        var names = ImmutableArray.CreateBuilder<Name>();
        foreach (var part in ParameterNames.Split(list))
        {
            var spec = part.Trim();
            if (spec.Length == 0)
            {
                continue;
            }

            var aliased = ParameterNames.TryAlias(spec, out var source, out var alias);
            var dot = !from && !aliased ? source.IndexOf('.') : -1;
            if (dot >= 0)
            {
                alias = source[..dot];
            }

            if (source.Length > 0 && alias.Length > 0)
            {
                names.Add(new(source, alias, aliased));
            }
        }

        return names.ToImmutable();
    }
}
