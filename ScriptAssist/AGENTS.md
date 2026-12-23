# ScriptAssist — implementation notes

Consumer setup and API examples: [README.md](README.md). Project split and test commands: [../AGENTS.md](../AGENTS.md). These notes describe implementation constraints and regression expectations; they do not guarantee complete language support.

## Boundaries

- Keep one assembly. Never reference `VapourSynthApi`, `AviSynthApi`, or the app; never load a native core or execute scripts.
- Keep language behavior here: type inference, `clip.` completion, `Symbol` mapping from dump DTOs, grouping, and browse. The host does not assemble language rules or map plugins.
- The host implements the collaborators: native dumps (`IVapourSynthNativeCatalog` / `IAviSynthNativeCatalog`), plugin-folder disk (`IScriptDirectory`), includes (`IIncludeSource`), installed packages (`IPackageDirectory`), and `IAssistSession`. The factory takes natives and builds `VapourSynthSymbolSource` / `AviSynthSymbolSource`.
- Disk I/O is `IFileSystemService` in `Services/` (System.IO.Abstractions plus a few helpers). That folder is separable. Call `File` / `Directory` / `Path` only through that service when the member exists on `IFileSystem` / `IPath`. `System.IO` leftovers (`IOException`, `FileMode`, `SearchOption`) stay fully qualified. Do not remove `System.IO` from implicit usings.
- Public types are the ones the app uses. Everything else is internal: `ILanguage`, the language profiles, binders, types, and `LanguageService`. Do not publish a member for a caller that does not exist. `ILanguage` is one contract; do not probe for optional side interfaces.
- Keep the consumer API centered on `ScriptLanguageFactory`, `GetAsync`, `BrowseAsync`, `PlanInsertAsync`, and `EditorAssist`. `ScriptLanguage` identifies the built-in languages. No Splat registration helper.
- Keep `LanguageService.AnalyzeAsync` internal. Tests have `InternalsVisibleTo` and own the synchronous `Analyze` extension. Consumers use `GetAsync`.
- `LanguageService` and `CatalogCache` remain language-agnostic. Do not special-case clip types in the engine.

### Out of scope

Unless explicitly requested, exclude full parsers/type checkers, eval/GScript scopes, stdlib/numpy/`__all__`, array/list element types, map keys, imported Python class *methods*, nested FrameEval function environments, Fraction members (`clip.fps.`), and `f.props`. Small static-analysis improvements remain appropriate.

A short Python prelude is bound: `os.path` string/bool helpers after `import os`, and builtins `str`/`int`/`float`/`len`/`hasattr`. Do not grow that into the standard library.

## Structure

| Location | Namespace suffix after `HanumanInstitute.ScriptAssist` | Role |
| --- | --- | --- |
| Project root | none | Public services, factory, catalog and file helpers |
| `Services/` | `.Services` | `IFileSystemService` / `FileSystemService`; extractable |
| `Models/` | none | Replies and explorer rows (public) and analysis models (internal); preserve namespace when moving files |
| `Utilities/` | none | Internal scanning and parsing helpers |
| `AviSynth/` | `.AviSynth` | Native catalog contract (public); language, parsing, binding, and type walking |
| `VapourSynth/` | `.VapourSynth` | Native catalog contract (public); language, parsing, binding, and type walking |
| `AvaloniaEdit/` | `.AvaloniaEdit` | Editor integration and popup presenters |

- Do not add an `Engine/` folder or share language global usings. Import language namespaces at composition points only.
- Static scanners, splitters, type tables, regex patterns, parsers, and binders are intentional. Do not turn them into services or `Symbol` extension methods.
- Prefer `IReadOnlyList` for stored lists and `IEnumerable` for streamed paths. Existing `Symbol.Parameters` is an array.
- Use the existing Validators dependency. `HasValue()` means non-null/non-empty, not non-whitespace; preserve whitespace checks and ordinary `Length == 0` checks.

## Lifecycle

### Enablement

- `IsEnabled` is a factory bool. While it is false, `Create` returns null, `Configure` only stores the key, and `EditorAssist` skips requests.
- `Refresh` and `BrowseAsync` still work while disabled. A service already obtained still analyzes; `LanguageService` does not take an enablement gate.

### Catalogs

- `ISymbolSource.Enumerate` runs in the background via `CatalogCache`. `Configure` remembers the key and can start enumeration; `Refresh` always starts it. Cancelling `GetAsync` cancels the wait, not native work.
- A first failure, or a failure under a new configuration key, yields an empty catalog. A forced refresh of the same key that throws keeps the last successful catalog. The cache retains the current task until configuration changes or refresh is forced.

### Invalidation

- `Refresh` invalidates every profile. `Configure` with a new catalog key invalidates its profile, including a key stored while disabled.
- `ILanguageService.Invalidate` increments a generation independently of catalog identity. It drops cached snapshots, the in-flight lookup, and the language's include caches in the same transition. In-flight analysis must not publish a stale snapshot.

### Snapshots

- `GetAsync` and `BrowseAsync` await the catalog, and await it again if a refresh replaced it meanwhile, then analyze off-thread, including cache hits.
- A snapshot masks the document and binds names, scopes, and imports. Languages overlay buffer symbols over native catalog entries when resolving members, calls, and hover. Requests overlay scopes at the caret, read the expression, and produce completion, insight, and hover.
- The snapshot key is **text + document path + catalog reference**, not editor version.
- `LanguageService` retains a small LRU of snapshots (multiple documents, evicting older revisions of the same path). Its retained-byte cap includes imported modules, scopes, and parameter strings. Cached snapshot sizes follow live binding views.
- Concurrent requests for the same key share one in-flight bind. Every caller awaits that task through its own token, and a build with no remaining waiters is cancelled.
- Binding performs additional scans; do not assume total analysis is linear. There is no incremental parser. Honor cancellation in potentially long scans.

### Editor

- `EditorAssist` owns attach/detach, cancellation, debounce, and stale-result rejection; presenters own popups.
- Keep parser internals out of wrap-size options; exposing `Reply` is sufficient.

## Includes and imports

### Resolution

- `IIncludeSource.Read(specifier, fromPath)` returns full resolved path + text, or null. The host owns search roots. `ScriptFiles` tries candidates through `IFileSystemService` and returns null for missing/unreadable paths so lookup can continue.
- Use absolute include paths directly; otherwise search beside the importing file, then host roots. Python tries `name.py`, `name.pyi`, `name/__init__.py`, and `name/__init__.pyi`. Leading dots are relative to that file's directory, never a rooted path produced by replacing dots.
- Track resolved paths to prevent cycles. Module identity is the resolved path.
- Pass `documentPath` through `GetAsync`/`Bind`. Unsaved buffers lack a sibling directory but can use configured roots.
- Python site-packages belongs in script search roots, never native autoload directories. Autoload AviSynth scripts are read through `IScriptDirectory.TryRead`.

### Caching and budgets

- Include caches retain file-local parses and resolved or missing paths. Each bind executes its own import graph under depth and work limits.
- The working set of an accepted snapshot is pinned (`DocumentBindings.RetainIncludes`), never that of a bind that only tests an insertion. Working-set pins skip entries above the unpinned byte cap and a larger pin ceiling.
- The include LRU is byte-capped for unpinned entries; small files are not count-capped.
- A bind that defers uncached imports because of the read budget can answer the request. The next request can retry even when the text is unchanged.

### Installed packages

- `ScriptPackages.List` inventories installed Python import names from the script roots; the host returns them from `IPackageDirectory`. `GetAsync` / `Analyze` do not load unimported packages.
- `InstalledPackageCache` owns the list and the rendered rows until `Refresh` or a new catalog key; the explorer window keeps neither.

## Lexing

- Preserve UTF-16 offsets when masking comments/strings or joining lines; retain newlines when masking. CRLF is one newline.
- AviSynth preprocessing order is **join continuations, then mask**. `BufferLexer` joins when `BackslashLineContinuations` is set, and both source views share that pass. A leading `\` can join a statement even inside a later triple-quoted string. Keep replacements the same length.
- Python joins `\` continuations outside strings and comments.
- AviSynth recognizes hash comments, `/* */`, `/[ ]/`, `[* *]`, triple quotes, and doubled quotes. Preserve the correct block closer for each opener.
- VapourSynth recognizes hash comments, single/double/triple quotes, and backslash escapes. Literal inference needs original RHS text, with comments removed and offsets aligned.
- Unterminated single-line strings recover at the next newline.
- Expression reading walks consecutive `()` / `[]` suffixes. Unwrap matching outer parentheses before call/ternary inference: `(core.std.BlankClip())` should retain its node type.
- `TypeRef.Root` means an empty completion path, never a stored value type. Empty assignment expressions and tuples must not become Root.

## Completion, insight, and hover

### Suppression

- Inside comments/strings, assistance is suppressed. Function headers suppress call insight.
- Function parameter names are silent in headers. Preserve header suppression at an unclosed EOF header (`HeaderEnd == End`). In `clip: vs.VideoNode`, `vs` may hover but `VideoNode` must not.
- `[` may commit a completion but must not trigger member completion.

### Lists and arguments

- Member lists are alphabetical; named-argument completions keep a higher priority so they stay above the rest of the list. Do not demote plugin namespaces on `clip.`.
- Named-argument completions insert `name=` and have no side hint. Hover on one is the parameter type.
- A named argument `name=` belongs to its call, even when unresolved; never fall through to a same-named local.
- Insight within brackets belongs to the enclosing call. Argument completion reuses the resolved call frame and skips `*`/`/` separators.
- Parameter names are language-specific (`OfPython` / `OfAviSynth`). `UnionByName` keeps native overload groups.

### Text

- Completion hints and hover share `Symbol.Tip`: the function signature, or the type only for locals, properties, plugin namespaces (`plugin` on `core.std` and `clip.std`), and enums. Suppress text identical to the identifier.
- Function `Signature` uses `DisplayName` (last dotted segment), so `core.std.BlankClip` shows `BlankClip(...)`. Catalog `Name` stays fully qualified.
- Enum hints list the available values (`Enum: A | B`).

### Size

- Wrap and truncation come from `AssistTipSize.Hint` and `Hover`; do not hard-code widths in presenters. Short tips size to content (MaxWidth, not Width).
- Hover defaults are wider than the completion side panel and also wrap call-insight headers (`OverloadProvider.CurrentHeader` is a wrapping block, not a one-line string).
- Fluent's tooltip chrome is 320px (`ToolTipContentMaxWidth`); hover must set MaxWidth on a `ToolTip` instance so that cap does not wrap signatures.

## AviSynth

- Compare identifiers ordinal-ignore-case.
- `last` is always a clip: `AviSynthBinder` never records another value for it, and every consumer reads the binding.
- Unknown called names default to clip except entries in `AviSynthInternals`; clip property syntax also uses that return table.
- Preserve explicit and implicit-first-clip call handling on one catalog signature. Bound `last.Crop` / `clip.Crop` skip the first clip; root `Crop(10,` and `BlankClip(length=100,` do the same when the first argument is not a clip (numbers, strings, and `name=` are not clips). Do not present implicit last as a second overload.
- Native `$InternalFunctions$` lists the same filter many times with one Param$ string; insight keeps one copy of each distinct signature.
- Bind function parameters/assignments in `BindingScope`; keep `last`, top-level assignments, and `global x =` in script names. Imported AVSI headers contribute signatures, never their parameter locals.
- A header without `{` ends before the next function, or at EOF if none follows. Retain incomplete parameter-list spans.
- Preserve `Default(x, y)` inference, clip preference in ternaries, and current last-assignment-wins behavior. Mask comments before looking for ternary delimiters.
- Header type words such as `string "Preset"` are not function calls; `String(5)` still is.

## VapourSynth

### Members and types

- Compare identifiers ordinally. Native catalogs alone supply `core.ns.Func`; do not expose those functions at statement root.
- Offer members only for a known receiver. `clip = core.std.BlankClip()` enables node properties and bound plugin namespaces; unknown receivers stay silent. Bound node completion filters video vs audio first arguments.
- Call return types do not depend on argument types: `core.ffms2.Source(src)` is still a node when `src` is untyped. `FromReturn` ignores empty semicolon parts; two or more return keys stay unknown. Node arrays currently collapse to the node type.
- Preserve node types through supported `+`, `*`, slice expressions, and Python `a if c else y` when the branches agree or one is unknown. Mixed known types stay unknown.
- Declare `Formats`/`Families` before `ModuleMembers` in `VapourSynthHostTypes` to avoid static initialization failures.

### Display names

- Display names come from `VapourSynthTypes.Display` / `DisplayReturn`: use `VideoNode`, not `vnode`, for local hints. Keep `[]` on parameter types (`color:float[]` is not `float`).
- A parameter named `format` with native type `int` displays as `VideoFormat` (BlankClip/`resize` format ids, and `clip.format`). Format constants (`vs.YUV420P8`) stay int. `VideoNode`/`AudioNode` on `vs` remain namespaces.
- `|` in a Python parameter is a union (`int | None` is optional int). Display unwraps `| None` and maps each remaining part; mixed unions stay joined with `|`.

### Assignments and history

- Bindings scan logical statements (brackets, `;`, `\` continuations) so assignments keep original RHS spans. Dotted assignments must not create locals.
- The last assignment in effect at the caret wins, at module level and in each function (`NameHistory`): hovering an earlier binding keeps that type after a later rebind; a later caret follows the later assignment.
- An assignment takes effect after its statement, so its right-hand side reads the previous value, while its target shows the new one (`NameWrite.Target`). Parameters are a function's first writes.
- Declarations and imports follow the same order, except that a function body can call functions that the module defines below it. Imports below it stay hidden, and `NameHistory` decides which writes are definitions.
- Binding a function body and querying a caret read module names through the same history (`BindingVisibility`), so inference, hover, and completion agree.
- A complete assignment with an unknown RHS clears a previous callable or namespace binding. Keep previous value types for unresolved filter wrappers, but not when the RHS is known to be something else (a tuple, including `()`, a collection, lambda, comparison, or mixed conditional). Preserve aliases through unfinished writes.

### Scopes

- Function scopes follow logical statements and the statement's initial indentation, including indented methods/nested defs. Blank/comment/masked-string lines must not end a body.
- Outer scopes overlay before inner scopes. Name lookup, aliases, and function symbols share that overlay; a later assignment shadows a function of the same name.

### Parameters and annotations

- Infer parameters from supported annotations/defaults, then two naming conventions: `clip` → VideoNode and `core` → Core. Do not guess `Input`, `src`, or `self`.
- Annotations map the last identifier through the type table (`VideoNode`, `AudioNode`, `VideoFrame`, `VideoFormat`/`Format`, `Core`, primitives). Column-0 `def` symbols, return annotations, and annotation-only names use the same table.
- Quoted forms, `Optional[T]`, and `T | None` unwrap; mixed unions stay unknown. Aliases such as `from vapoursynth import VideoNode as Node` resolve through bound names.

### Modules

- `VapourSynthBindingState` owns names, declarations, scopes, and history for one document or imported module; `VapourSynthModuleGraph` owns traversal and module identity. Only synthetic `::` package prefixes are merged; two resolved files never share exports.
- Imports follow source order and function scope. Imported `.py` definitions enter the importing document through `import`/`from`; do not expose every discovered file at root.
- `from module import` does not bind the module name. A `script:id` member is a module, not a function call.
- An unresolved import clears an earlier value of its name when it always runs: at the base indentation of its scope, also after `;`. In the suite of a compound statement it may be an alternative, so it keeps the value.

### Classes

- Imported-module exports use column-zero defs and classes. A column-0 `class Name` in an imported or listed package is an insertable export; nested methods stay out. Do not walk bases.
- Constructor insight reads that class body's `def __init__` at the class indent, dropping a leading `self`/`cls`. Skip PEP 695 type parameters after the class name so the body still binds.
- A class without an explicit constructor has a `Class` hint and inserts as a qualified name.
- Keep declared members of Enum, Flag, ABC, and Protocol classes available on `Name.`.

## Functions Explorer

### Browse

- `ILanguage.Browse` groups native plugins, imported aliases, This file, and (VS) installed packages not already in `ScriptModules` and whose name the document does not bind to a value or declaration. Skip `vs` / `vapoursynth` script modules.
- VS groups are This file then ordinal; AVS buckets stay This file / Internal / Plugin / Autoload. AviSynth `User` is labeled Autoload. Function names are sorted ordinal-ignore-case.
- Each unimported package gets its own execution graph and import budgets. A traversal that skips uncached work does not publish reusable Explorer rows. Recent rows share a byte cap across document paths and package names.
- Rows carry an internal `BrowseOrigin` (native, document, or script module with the package to import), which insertion checks.

### Insertion

- `ILanguage.PlanInsert` owns explorer insertion. The host passes the row, the current text, and the caret, then applies the returned `InsertionPlan` from last edit to first as one undo step; null means blocked.
- A plan is discarded when the text, caret, editor, language, or path changes, while it is pending. `LanguageService` cancels a pending plan when the catalog generation changes, and marks a finished one through `InsertionPlan.Invalidated`, whoever caused the refresh.
- `InsertedCall` reads the callee from the text the plan would produce, with any receiver before the caret. Comments, strings, and text that joins a neighboring identifier are blocked.
- VapourSynth binds that text and resolves the callee with the same `Resolve` as call insight. It must reach the row's own module, catalog function, or definition in this file.
- AviSynth resolves the same callee, so `last.` and other clips work as receivers. It checks this file's functions for This file rows, and the current catalog for the others unless this file replaces the function.
- When the package name is unbound, `VapourSynthImports.Place` puts a column-0 `import` after the shebang, encoding, docstring, and header imports. A name the document uses for something else is never taken over.
- An unclosed string or import in the prologue does not move the import into that construct, and an import never splits a logical line: after `import os; x = (` it follows the whole statement.
- A call never precedes the import or, at module level, the definition it needs: such a caret is blocked.
- Imports deferred by the read budget are read in further binds, up to `InsertionBindLimit`. A name that is still unread is not guessed.
- Inserted text uses the document newline, or `Environment.NewLine` when the document has none.

## Reference host

`ScriptAssistService` passes native dump adapters, `AviSynthPluginDirectory`, and include sources into the factory. `FrameworkDetectionService` configures keys after the process loader has opened the system library; the factory must not load that library. `EnhanceEditorWithAutoComplete` is the enablement setting; `BindableTextEditor` implements `IAssistSession` and maps `ScriptKind` to `ScriptLanguage`.

## Tests

- User-facing coverage is primary: completion items, call insight, and hover as `Analyze` returns them. If a name can be completed, called, and hovered, lock the surfaces that can disagree (list vs insight vs hover). Engine and parser tests do not substitute for that.
- Put new editor-visible behavior in `User/`; ad-hoc lexer/parser edges stay in the language files. `Integration/` uses the installed engines and packages; it is explicit, run with `-explicit only`. Avalonia editor tests live in `SynthMultiViewer.Tests/EditorCompletionTests`.
- Unqualified native names lock once on hover; insight wrap locks wrap/`MaxWidth` only. Do not add `Symbol.DisplayName`/`Signature` facts for the same string.
- Assert argument mapping with `insight.SelectedParameter()`; the words around it belong to `CompletionDataTests`.
- Supply catalogs with `FakeSymbolSource`. Use realistic native signatures, including `clip:vnode;` return strings. Import graphs use a `Read` local function at the end of Prepare, wrapped as `Includes(Read)` for `IIncludeSource`.
- Test inside and after function scopes, header silence, and `vs` annotation hover. Include comments and multiline/incomplete input.
- Prefer representative installed/sibling scripts: xClean trailing `\`, FrameRateConverter leading `\` and `[** *]`/triple quotes, Shader, and havsfunc.
