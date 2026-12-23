using System.Collections.Immutable;
using static HanumanInstitute.ScriptAssist.VapourSynth.VapourSynthClassRanges;
using static HanumanInstitute.ScriptAssist.VapourSynth.VapourSynthScopeLinks;

namespace HanumanInstitute.ScriptAssist.VapourSynth;

/// <summary>
/// Stores a Python module's file-local declarations and statements in source order.
/// </summary>
internal class VapourSynthModuleParse(ImmutableArray<VapourSynthModuleParse.Statement> statements)
    : IncludeEntry, IIncludeParse<VapourSynthModuleParse>
{
    /// <summary>
    /// Gets the ordered statements to execute against a module graph.
    /// </summary>
    public ImmutableArray<Statement> Statements { get; } = statements;

    /// <summary>
    /// Gets whether module execution needs the standard inference environment.
    /// </summary>
    public bool UsesInference { get; } = statements.Any(static statement =>
        statement.Annotation != null || statement.Text.Length > 0);

    /// <inheritdoc />
    public override long Bytes { get; } = EntryBytes(statements);

    /// <summary>
    /// A Python declaration or a statement that must be applied during module execution.
    /// </summary>
    internal readonly record struct Statement(
        string Text, Symbol? Declaration = null, string? Annotation = null, PythonImport? Import = null,
        bool Unclosed = false);

    /// <inheritdoc />
    public static VapourSynthModuleParse Parse(string text, LexerOptions lexer, CancellationToken token)
    {
        var (masked, quoted) = BufferLexer.MaskViews(text, lexer, token, trackLiterals: false);
        var clean = masked.Code;
        var statements = StatementScanner.Scan(clean, token);
        FunctionScopes(clean, quoted, statements, token, out var innerAt);
        var classes = ClassRanges(clean, statements, token);
        var result = ImmutableArray.CreateBuilder<Statement>();
        for (var i = 0; i < statements.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var span = statements[i];
            var inner = innerAt[i];
            if (OwnedByClass(span.Start, classes, inner))
            {
                continue;
            }

            if (inner != null)
            {
                if (span.Start == inner.Start && IndentAt(clean, span.Start) == 0)
                {
                    var parameters = inner.Parameters as string[] ?? [..inner.Parameters];
                    result.Add(new("", new(inner.Name, parameters), inner.ReturnAnnotation));
                }

                continue;
            }

            if (classes.TryGetValue(span.Start, out var definition) && IndentAt(clean, span.Start) == 0)
            {
                result.Add(new("", ClassExport(quoted, clean, i, definition, statements, innerAt)));
                continue;
            }

            var import = PythonImport.Read(quoted, span.Start, span.End);
            result.Add(import != null ? new("", Import: import) : new(quoted[span.Start..span.End], Unclosed: span.Unclosed));
        }

        return new(result.ToImmutable());
    }

    // Counts retained source fragments, import facts, and declarations for eviction.
    private static long EntryBytes(ImmutableArray<Statement> statements)
    {
        var bytes = 64L;
        foreach (var statement in statements)
        {
            bytes += 24 + StringBytes(statement.Text) + StringBytes(statement.Annotation);
            if (statement.Import is { } import)
            {
                bytes += StringBytes(import.From);
                foreach (var name in import.Names)
                {
                    bytes += 24 + StringBytes(name.Source) + StringBytes(name.Alias);
                }
            }

            if (statement.Declaration != null)
            {
                bytes += SymbolBytes(statement.Declaration);
            }
        }

        return bytes;
    }
}
