# ScriptAssist

Completion, call insight, and hover for **VapourSynth** and **AviSynth** scripts. Use it with [AvaloniaEdit](https://github.com/AvaloniaUI/AvaloniaEdit) or without an editor.

ScriptAssist only reads text and the function lists you supply. It never runs scripts, needs no Python runtime, and never loads VapourSynth or AviSynth itself.

It targets .NET 11. Add a project reference:

```xml
<ProjectReference Include="path/to/ScriptAssist/ScriptAssist.csproj" />
```

## Quick start

Create one factory for the application, then attach an assistant to each editor:

```csharp
using HanumanInstitute.ScriptAssist;
using HanumanInstitute.ScriptAssist.AvaloniaEdit;

var factory = new ScriptLanguageFactory(vapoursynthNative, avisynthNative, avisynthAutoload);

var assist = new EditorAssist(editor, session);
assist.Attach();
```

Keep `assist` for the editor's lifetime and call `Dispose()` when finished. `session` is your `IAssistSession`: it supplies the current language service, document path, and enabled state, and handles refresh.

| Shortcut | Action |
| --- | --- |
| Ctrl+Space | Completion |
| Ctrl+Shift+Space | Call insight |
| Ctrl+Shift+R | Refresh catalogs |
| Escape | Dismiss |

## What you supply

| Factory argument | Interface | Supplies |
| --- | --- | --- |
| `vapoursynth` | `IVapourSynthNativeCatalog` | VapourSynth plugin functions |
| `avisynth` | `IAviSynthNativeCatalog` | AviSynth functions |
| `avisynthAutoload` | `IScriptDirectory` | AviSynth autoload folders and scripts |
| `vapoursynthIncludes` | `IIncludeSource` (optional) | Imported Python files |
| `avisynthIncludes` | `IIncludeSource` (optional) | Imported AviSynth scripts |
| `vapoursynthPackages` | `IPackageDirectory` (optional) | Installed Python packages, for browsing |

**Native catalogs** return plain rows copied from the engine:

- `VapourSynthFunction`: namespace, name, and the native argument and return strings.
- `AviSynthFilter`: name, native parameter string such as `c[left]i[top]i`, and category.

**Include sources** return a file's full path and text, or `null` when it is unavailable. `ScriptFiles.PythonModule` and `ScriptFiles.AviSynth` do the lookup for you: beside the importing file first, then in the folders you pass.

`ScriptPackages.List` finds installed package names for `IPackageDirectory`.

## Use without an editor

```csharp
var service = factory.Create(ScriptLanguage.VapourSynth);
if (service != null)
{
    Reply reply = await service.GetAsync(text, caret, cancellationToken, documentPath);
}
```

`Reply` holds the completion items, call insight, and hover text. Pass `documentPath` so imports beside the script can be found.

Discard any result if the text, caret, language, or path changed while you awaited it.

## Browse and insert functions

List the available functions, then plan how to insert the chosen one:

```csharp
IReadOnlyList<BrowseGroup> groups = await factory.BrowseAsync(
    ScriptLanguage.VapourSynth, text, cancellationToken, documentPath);

InsertionPlan? plan = await factory.PlanInsertAsync(
    ScriptLanguage.VapourSynth, function, text, caret, cancellationToken, documentPath);
```

The plan adds a missing `import` when one is needed. To apply it:
12.2.1
1. Stop if `plan` is null: the function cannot be called at that position, for example inside a comment.
2. Discard it if the document changed or `plan.Invalidated` is cancelled.
3. Apply `Edits` from last to first, as one undo step.
4. Set the caret to `Caret`.

Refreshing while a plan is pending cancels its task.

## Refresh and settings

- **`Configure(language, catalogKey)`** loads a catalog ahead of time. Call it again with a new key when library or plugin settings change. Otherwise, catalogs load on first use.
- **`Refresh()`** reloads the catalogs and clears cached imports and packages. Call it after plugins or imported files change on disk.
- **`IsEnabled = false`** makes `Create` return null, so no assistance runs. Browsing, inserting, and `Refresh()` still work.

If a catalog fails to load, it is empty. If only a refresh fails, the previous catalog is kept.

## Limits

Type inference is partial; this is not a Python or AviSynth interpreter. It covers core and clip members, plugin functions, local variables, and functions and classes from imported scripts.

It does not cover:

- the Python standard library (beyond a few builtins and `os.path` helpers), numpy, or `__all__`
- methods on Python class instances
- list element types, map keys, or `f.props`
- AviSynth `Eval` and GScript scopes
- functions nested in `FrameEval`

## Development

Implementation notes: [AGENTS.md](AGENTS.md). Run the tests from the repository root:

```bash
dotnet build ScriptAssist.Tests/ScriptAssist.Tests.csproj
dotnet ScriptAssist.Tests/bin/Debug/net11.0/ScriptAssist.Tests.dll
```

The tests do not support `dotnet test`.
