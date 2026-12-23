# Synth Multi-Viewer — laws

Language-engine invariants: [ScriptAssist/AGENTS.md](ScriptAssist/AGENTS.md).

## Split

| Place | Owns |
|---|---|
| AviSynthApi / VapourSynthApi | Throwaway core, copy metadata out |
| ScriptAssist | `Symbol`, grouping, bind, browse, hover, mapping from dump DTOs |
| App | Engine paths, dump adapters, plugin-folder disk via `IFileSystemService`, window, insert |

- ScriptAssist never loads a native core. The app never groups plugins or decides what Autoload means.
- Native path probes in the Api projects stay on the real disk, not `IFileSystemService`.
- `IEnvironmentService` (CLI, version, app-data folder) stays in the app. It is not an include or catalog collaborator.
- Do not inject `Func<>` or a delegate as a collaborator. Name the role.

## Run tests

These are xunit.v3 executables. `dotnet test` / VSTest is unsupported.

```bash
dotnet build Path/To.Tests.csproj
dotnet Path/To.Tests/bin/Debug/<tfm>/To.Tests.dll
```

- `-class` needs the fully qualified type name. Combining `-class` and `-method` is AND.
- Build the app project before UI tests. Skipping project dependencies leaves stale markup in the test output.
- Run `SynthMultiViewer.Tests` with `-parallel none`. The headless dispatcher is not thread-safe.
- Do not mix UI-thread facts and a headless session `Dispatch` in the same test project. That combination hangs after discovery.
