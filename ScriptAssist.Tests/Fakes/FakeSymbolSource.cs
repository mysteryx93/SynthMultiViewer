namespace HanumanInstitute.ScriptAssist.Tests;

/// <summary>
/// Supplies catalog symbols and counts enumerations. The reply receives the number of the enumeration.
/// </summary>
internal class FakeSymbolSource(Func<int, IReadOnlyList<Symbol>> reply) : ISymbolSource
{
    private int _enumerations;

    public FakeSymbolSource(params IReadOnlyList<Symbol> symbols) : this(_ => symbols)
    {
    }

    public int Enumerations => Volatile.Read(ref _enumerations);

    public IReadOnlyList<Symbol> Enumerate() => reply(Interlocked.Increment(ref _enumerations));
}
