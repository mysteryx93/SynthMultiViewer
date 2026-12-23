namespace HanumanInstitute.ScriptAssist.Tests;

/// <summary>
/// Counts and optionally pauses binds of a real language, and records the thread that lists members.
/// </summary>
internal class FakeLanguage(ILanguage inner, ManualResetEventSlim? started = null,
    ManualResetEventSlim? proceed = null) : ILanguage
{
    public int Binds;

    public Thread? LastMembersThread { get; set; }

    public LexerOptions Lexer => inner.Lexer;
    public StringComparison Comparison => inner.Comparison;
    public IReadOnlyList<Symbol> Keywords => inner.Keywords;

    public DocumentBindings Bind(PreparedDocument document, IReadOnlyList<Symbol> catalog, CancellationToken token,
        string? documentPath = null)
    {
        Interlocked.Increment(ref Binds);
        started?.Set();
        if (proceed?.Wait(TimeSpan.FromSeconds(10)) == false)
        {
            throw new TimeoutException("The test did not release the bind.");
        }

        return inner.Bind(document, catalog, token, documentPath);
    }

    public IReadOnlyList<Symbol> Members(TypeRef type, IReadOnlyList<Symbol> catalog, DocumentBindings bindings)
    {
        LastMembersThread = Thread.CurrentThread;
        return inner.Members(type, catalog, bindings);
    }

    public TypeRef TypeOf(IReadOnlyList<PathSegment> segments, DocumentBindings bindings,
        IReadOnlyList<Symbol> catalog) => inner.TypeOf(segments, bindings, catalog);

    public CallResolution? ResolveCall(IReadOnlyList<PathSegment> callee, DocumentBindings bindings,
        IReadOnlyList<Symbol> catalog) => inner.ResolveCall(callee, bindings, catalog);

    public bool OmitsFirstClip(CallResolution resolved, Symbol overload, string firstArgument,
        DocumentBindings bindings, CancellationToken token) =>
        inner.OmitsFirstClip(resolved, overload, firstArgument, bindings, token);

    public HoverInfo? Hover(string code, CaretPath path, DocumentBindings bindings, IReadOnlyList<Symbol> catalog,
        CallWalk call) => inner.Hover(code, path, bindings, catalog, call);

    public string? ParameterName(string parameter) => inner.ParameterName(parameter);

    public IReadOnlyList<BrowseGroup> Browse(IReadOnlyList<Symbol> catalog, DocumentBindings bindings,
        CancellationToken token, string? documentPath) => inner.Browse(catalog, bindings, token, documentPath);

    public InsertionPlan? PlanInsert(BrowseFunction function, string text, int caret, DocumentBindings bindings,
        IReadOnlyList<Symbol> catalog, CancellationToken token, string? documentPath) =>
        inner.PlanInsert(function, text, caret, bindings, catalog, token, documentPath);

    public void Invalidate() => inner.Invalidate();

    public void ReleaseDocument(string? documentPath) => inner.ReleaseDocument(documentPath);
}
