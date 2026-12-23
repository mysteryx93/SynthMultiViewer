# ScriptAssist

Completion, call insight, and hover for **VapourSynth** and **AviSynth**, with an [AvaloniaEdit](https://github.com/AvaloniaUI/AvaloniaEdit) integration and a headless API.

ScriptAssist analyzes text and supplied catalogs. It requires no Python runtime, never executes scripts, and never loads a native core itself.

Targets .NET 11. Uses `Avalonia.AvaloniaEdit` and `HanumanInstitute.Validators`. Add a project reference:

```xml
<ProjectReference Include="path/to/ScriptAssist/ScriptAssist.csproj" />
```

## Attach to an editor

Supply native catalog dumps and AviSynth plugin-folder disk (see [Catalogs](#catalogs)). Include sources are optional.

```csharp
using HanumanInstitute.ScriptAssist;
using HanumanInstitute.ScriptAssist.AvaloniaEdit;

var factory = new ScriptLanguageFactory(vapoursynthNative, avisynthNative, avisynthAutoload);

var assist = new EditorAssist(editor, session);
assist.Attach();
```

`session` is an `IAssistSession` (current language service, path, enablement, refresh). Keep `assist` for the editor's lifetime and call `Dispose()` when finished.

Function signatures omit the `core.ns.` prefix.

Shortcuts: **Ctrl+Space** completion, **Ctrl+Shift+Space** call insight, **Ctrl+Shift+R** catalog refresh, **Escape** dismiss.

## Use without an editor

```csharp
var service = factory.Create(ScriptLanguage.VapourSynth)!;
Reply reply = await service.GetAsync(text, caret, cancellationToken, documentPath);
```

`Reply` contains completion items, call insight, and hover text. Discard it if the document, caret, language, or path changed while awaiting it. `Create` returns null while `IsEnabled` is false.

```csharp
IReadOnlyList<BrowseGroup> groups = await factory.BrowseAsync(
    ScriptLanguage.VapourSynth, text, cancellationToken, documentPath);
InsertionPlan? plan = await factory.PlanInsertAsync(
    ScriptLanguage.VapourSynth, function, text, caret, cancellationToken, documentPath);
```

`BrowseAsync` uses the same catalog and snapshot as `GetAsync`. It still runs while `IsEnabled` is false. Supply an `IPackageDirectory` to list installed VapourSynth packages that the script does not import; they do not appear in completion until it does. `ScriptPackages.List` finds them under plugin and site-package roots. The names and rows are kept until `Refresh`.

`PlanInsertAsync` decides how a browsed function is written at the caret, including a missing `import`. Apply `Edits` from last to first as one undo step, then set `Caret`. It returns null when the call would not reach the function there: the caret is in a comment or string or after another expression, its module name was reassigned, the imports it needs are below, or a refresh removed it. Discard the plan if the document, caret, language, or path changed while awaiting it, or if `Invalidated` is cancelled. A refresh while planning cancels the task.

## Catalog lifecycle

Catalogs load on first request. Call `factory.Configure(language, catalogKey)` to prefetch or when native library/plugin settings change; choose a key representing those settings. `factory.Refresh()` forces enumeration again. Catalog callbacks run in the background; exceptions produce an empty catalog.

`factory.IsEnabled` defaults to true. When false, `EditorAssist` skips requests, `Configure` only remembers the key, and `Create` returns null. `Refresh()` still re-enumerates catalogs. After re-enabling, the next request uses the current catalog.

## Catalogs

The host copies native metadata (`VsCatalog.Read` / `AvsCatalog.Read`) into dump DTOs. The factory maps those to `Symbol` (`VapourSynthSymbolSource`, `AviSynthSymbolSource`). Do not map plugins in the app.

**VapourSynth:** return one `VapourSynthFunction` per plugin function, with its namespace, name, native argument string, and API4 return string. Multiple return keys remain untyped.

**AviSynth:** return the filter names and native parameter strings as `AviSynthFilter` rows, for example `Crop` with `c[left]i[top]i`.

## Includes

Pass optional `IIncludeSource` instances to follow external scripts. Each `Read` returns an `IncludeFile` with its resolved full path and text, or `null` when unavailable. The host owns search directories.

```csharp
var factory = new ScriptLanguageFactory(
    vapoursynthNative, avisynthNative, avisynthAutoload, pythonIncludes, avisynthIncludes, pythonPackages);
```

`ScriptFiles` uses absolute paths directly; otherwise it tries paths beside `fromPath`, then the supplied directories, through `IFileSystemService`. Missing or unreadable candidates are skipped so later paths are tried. AviSynth uses the supplied filename, including its extension; Python tries `name.py`, `name.pyi`, `name/__init__.py`, and `name/__init__.pyi`. Leading-dot Python imports resolve relative to the importing file. Include plugin or site-packages directories in the host's roots as needed.

Pass the open document's path for sibling imports. Unsaved buffers can still use supplied search roots. Autoload AviSynth scripts are parsed and merged into the AviSynth catalog.

The language caches each file's declarations and import statements by resolved path. It also caches successful and failed lookups by specifier and importing path. Each bind follows its own import graph with depth and work limits. When the read budget defers an import, the next request can retry the same document text. The document's working set is pinned so a later edit of the same file does not cascade-reread. Factory `Refresh` or `Configure` with a new catalog key still drop the cache. Files that fall out of the cache and the working set are read again.

## Scope

Type inference and import parsing are partial. Supported assistance includes core/node members, catalog signatures, local bindings, and imported script function headers. This is not a full Python or AviSynth interpreter.

Imported Python classes with an explicit `__init__` provide constructor insight and insert as calls. Classes without one show a class hint and insert a qualified name. Members declared on recognized Enum, ABC, and Protocol classes remain available for completion.

Outside scope: stdlib/numpy analysis, `__all__`, general Python instance members, array/list element types, map keys, `f.props`, GScript/Eval scopes, and nested FrameEval function environments.

## Tests

Run from the repository root:

```bash
dotnet build ScriptAssist.Tests/ScriptAssist.Tests.csproj
dotnet ScriptAssist.Tests/bin/Debug/net11.0/ScriptAssist.Tests.dll
```

The tests use the xunit.v3 executable runner, rather than `dotnet test` / VSTest. Implementation notes: [AGENTS.md](AGENTS.md). Repository test contract: [../AGENTS.md](../AGENTS.md).
