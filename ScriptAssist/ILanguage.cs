namespace HanumanInstitute.ScriptAssist;

/// <summary>
/// A catalog-driven language profile.
/// </summary>
internal interface ILanguage
{
    /// <summary>
    /// Gets comment and string rules.
    /// </summary>
    LexerOptions Lexer { get; }

    /// <summary>
    /// Gets identifier comparison for this language.
    /// </summary>
    StringComparison Comparison { get; }

    /// <summary>
    /// Gets static keywords offered at the statement root.
    /// </summary>
    IReadOnlyList<Symbol> Keywords { get; }

    /// <summary>
    /// Collects assignments, aliases, and buffer-declared functions from a prepared document.
    /// </summary>
    DocumentBindings Bind(PreparedDocument document, IReadOnlyList<Symbol> catalog, CancellationToken token,
        string? documentPath = null);

    /// <summary>
    /// Types a dotted, called, or indexed expression.
    /// </summary>
    TypeRef TypeOf(IReadOnlyList<PathSegment> segments, DocumentBindings bindings, IReadOnlyList<Symbol> catalog);

    /// <summary>
    /// Lists members of a receiver, including catalog functions when the receiver is a namespace or bound plugin.
    /// </summary>
    IReadOnlyList<Symbol> Members(TypeRef type, IReadOnlyList<Symbol> catalog, DocumentBindings bindings);

    /// <summary>
    /// Resolves a callee expression to catalog overloads.
    /// </summary>
    CallResolution? ResolveCall(IReadOnlyList<PathSegment> callee, DocumentBindings bindings, IReadOnlyList<Symbol> catalog);

    /// <summary>
    /// Returns true when the first catalog clip is supplied by <c>last</c> or the receiver,
    /// not by the argument under the caret.
    /// </summary>
    bool OmitsFirstClip(CallResolution resolved, Symbol overload, string firstArgument, DocumentBindings bindings,
        CancellationToken token) => resolved.ImplicitReceiver;

    /// <summary>
    /// Describes the identifier at the caret, or null when nothing useful is known.
    /// <paramref name="call"/> is the call already resolved around it.
    /// </summary>
    HoverInfo? Hover(string code, CaretPath path, DocumentBindings bindings, IReadOnlyList<Symbol> catalog,
        CallWalk call);

    /// <summary>
    /// Returns the argument name for a catalog or header parameter string.
    /// </summary>
    string? ParameterName(string parameter);

    /// <summary>
    /// Projects catalog symbols and the current snapshot into explorer groups.
    /// Unimported packages are listed without entering completion.
    /// </summary>
    IReadOnlyList<BrowseGroup> Browse(IReadOnlyList<Symbol> catalog, DocumentBindings bindings,
        CancellationToken token, string? documentPath);

    /// <summary>
    /// Plans how an explorer function is written at the caret, or returns null when the document cannot call it there.
    /// </summary>
    InsertionPlan? PlanInsert(BrowseFunction function, string text, int caret, DocumentBindings bindings,
        IReadOnlyList<Symbol> catalog, CancellationToken token, string? documentPath);

    /// <summary>
    /// Drops remembered includes and other bind-lifetime caches.
    /// </summary>
    void Invalidate();

    /// <summary>
    /// Drops the include working set for a document that is no longer retained.
    /// </summary>
    void ReleaseDocument(string? documentPath);
}
