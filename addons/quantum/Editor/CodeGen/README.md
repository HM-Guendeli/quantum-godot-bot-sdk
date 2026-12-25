# Code generation (`Editor/CodeGen/`)

Runs the release's `.qtn` code generator (`Sdk/Editor/Assemblies/Quantum.CodeGen.Qtn.dll`) inside the Godot editor,
as shipped: no host program, no NuGet package, no generator of ours (DEC-030, DEC-033). It is Unity's
`QuantumCodeGenQtn` ported without its settings asset, MVID check, logging and view folder (DEC-047). Design:
`docs/architecture/project-layout.md` (PL) section 6 in the Quantum Godot repository.

| Type | Does |
|---|---|
| `QtnCodeGen` | `Run(projectDir)`: every `*.qtn` under `QuantumUser/` (ordered by file name, as Unity) into `QuantumUser/Simulation/Generated/`. Drops the Unity output kinds (`UnityPrototypeWrapper`, `UnityPrototypeAdapters`, `UnityLegacyAssetBase`). Options: `CreateOptions()`, Unity's default `new GeneratorOptions()` with `NewLine = CRLF`. |
| `QtnCodeGenResult` | `Success`, `Diagnostics`, `QtnFiles`, `WrittenFiles`, `DeletedFiles`, `Elapsed`. |
| `QtnCodeGenDiagnostic` | One error or warning: `Path`, `Line`, `Column`, `Message`, `IsError`; prints as `path(line,column): error: message`. |
| `GeneratedFileWriter` | `Write(outputDir, files, written, deleted)`: Unity's `UpdateScriptsDirectory`. Splits `Contents[i]` into `Name.Part{i+1}.cs`, renames a `FormerNames` file (its `.cs.uid` moves with it, as Unity's `.meta`), leaves files with unchanged content untouched, deletes orphaned `*.cs` and their `.cs.uid`. |
| `QtnFileWatcher` | A `[Tool]` node, child of the plugin. `Start(projectDir)` runs the codegen once, then again after every burst of changes under `QuantumUser/` (outside `Generated/`), once 0.5 s (`DebounceSeconds`) pass without one; `Stop()`. `IsWatching`, `RunCount`, `RunPending`, `StartResult` (the result of the run at `Start`). |

`QuantumEditorPlugin` (`Editor/QuantumEditorPlugin.cs`) runs it on three triggers (DEC-008): "Project → Tools →
Quantum → Run Qtn CodeGen", its `QtnFileWatcher` (when the plugin loads and after `.qtn` changes), and `_Build()`
before play. The editor command line (`--quantum-codegen`, `--quantum-bake`, `Editor/CommandLine/README.md`) reports
the watcher's run at load (`QtnFileWatcher.StartResult`) and quits with an exit code. Each run prints the diagnostics (errors with `GD.PushError`, warnings with `GD.PushWarning`) and a
summary line when files changed or the run failed, and rescans the editor's file system when files changed, through
the plugin's `RequestRescan` (DEC-121): `Scan()` now, or, while a scan runs or its thread is not yet joined (Godot
ignores the call then, `docs/known-godot-issues/godot-editor-scan-ignored-while-scanning.md`), at the end of the next
scan. No single `Scan()` call is relied on. That matters at the editor's start too: Godot enables the plugins inside
its first scan, after that scan has listed the folders, so the first scan misses what the startup run writes, and a
`Scan()` called there runs the first scan again from inside itself (Godot 4.7.2: plugin initialisation re-entered,
`ERROR: Condition "p_enabled && addon_name_to_plugin.has(addon_path)" is true.`). `IsScanning()` is true then, so the
rescan waits for the first scan's end, where a scan starts normally and lists the files
(`docs/known-godot-issues/godot-editor-scan-during-first-scan.md`, measured by `repro/X020/`). An import-only run
(`--import`) quits during that rescan; Godot logs `WARNING: Scan thread aborted...` and the import is complete. The
warning appears only when that run's codegen changed files, which are on disk for the next editor start; it is
expected: Godot 4.7.2 does not put `--import` in `OS.GetCmdlineArgs()`, so the plugin cannot tell an import run from
an editor start and skip the rescan.

## The watcher

`QtnFileWatcher` uses two `FileSystemWatcher`s on `QuantumUser/`, with subfolders: one for `*.qtn` files (written,
created, deleted, renamed) and one for folders (created, deleted, renamed), because a folder moved in or out raises
no event for the `.qtn` files inside it. Events inside `Generated/`, the codegen's own output, are ignored. A buffer
overflow counts as a change. The codegen runs once no event has come for 0.5 s, so a save that writes a file several
times, or a checkout that changes several files, is one run. It is a file system watcher and not an editor focus check
(R001 open question 4) because it also sees a `.qtn` saved in an IDE while the editor is in the background, which is
how an IDE triggers generation (PL section 6), and because it works in the headless editor, where it is tested.

The run at `Start` covers what the watcher cannot see: `.qtn` changes made while the editor was closed (a checkout, a
pull) and a deleted `Generated/`. The editor loads the last game assembly that built, from `.godot/mono/temp/bin/`,
even when the sources no longer build, so the plugin loads and this run repairs `Generated/` (PL section 11, open
point 4; the check's step "import writes a missing asset index and Generated/" covers it). A game folder without
`QuantumUser/` is not watched; the run at `Start` reports the setup error.

## Before play

Godot calls the plugins' `_Build()` in the order it added them, and its own C# plugin, which builds the game, comes
first (`EditorData::call_build`, Godot 4.7); a failed C# build stops there. `_Build()` therefore runs after the build:
when its codegen writes or deletes a generated file, that file was not in the build, so it reports
`Quantum: Qtn CodeGen changed <n> generated files after Godot's C# build; play again to build them.` and returns
`false`, which cancels play; the next play builds them. With the watcher running this happens only after a change it
could not see. A codegen error also returns `false`. Otherwise `_Build()` bakes the stale scenes and rebuilds the
asset index (`Editor/Baking/README.md`), with the types the editor loaded before the build: Godot loads the new
assembly after play has started. Once it has, the plugin rebakes the levels and entity prototype scenes baked with the previous
gameplay assembly, after play stops (`Editor/Baking/README.md`, "Gameplay types").

## Recovery

| Case | What happens |
|---|---|
| `Generated/` deleted, or `.qtn` files changed while the editor was closed | The plugin loads from the last built assembly; the watcher's first run regenerates. |
| A broken `.qtn` | The run reports `path(line,column): error: message` and writes nothing; fix the file, the watcher regenerates. |
| The C# build fails because generated code is out of date | Play stops at Godot's build (our `_Build()` is not called). Run "Run Qtn CodeGen" or save the `.qtn` again, then play. |
| No built assembly at all (a fresh clone, `.godot/` deleted) and sources that do not build | The plugin cannot load, so nothing of ours runs. Godot 4.7.2 opens the project without it and keeps it enabled. Restore `Generated/` from version control (`git restore QuantumUser/Simulation/Generated`), build, and start the editor again. This is why `Generated/` is committed. |

## Invariants

- Nothing is written on any error: generator errors are collected before the writer runs, and the writer checks
  every output (plain `*.cs` file name, no file generated twice, no user folder) before it writes the first file. An
  IO error during the write is reported with what was written before it.
- Output goes only into `QuantumUser/Simulation/Generated/`: names with a path, a drive or `..` are refused.
- A file whose content is unchanged keeps its bytes and write time, so an unchanged `.qtn` set causes no rebuild; a
  deleted `.qtn` removes its types on the next run (there is no stamp file).
- The editor never opens the files in `Sdk/Editor/Assemblies/`: the references are copied to the build output, and
  Godot loads the game and its dependencies from there into its collectible load context. The addon upgrade can
  therefore replace the addon, `Sdk/` included, while the generator is loaded (`QuantumEditorPluginSuite` opens each of the three DLLs
  exclusively after a codegen run).
- The output is CRLF on every OS. A game's repository should pin `QuantumUser/Simulation/Generated/*.cs` to
  `text eol=crlf` in its `.gitattributes`, so every checkout has the bytes the generator writes. Godot's own text files
  (`.tres`, `.tscn`, `.godot`, `.import`, `.uid`, `.cfg`) are LF on every OS and get `text eol=lf` (X007; the addon
  `README.md` lists the lines).
- `QtnCodeGen` prints nothing and throws only for a missing argument; parse errors (an `AggregateException` of
  `CompileError`s, because the generator parses in parallel) become diagnostics with path, line and column.
  Semantic errors come without a position (`<unknown>`) and are reported as they are.

## Threading

Editor main thread: the menu, `_Build()`, `QtnFileWatcher._Process` and the tests call it there. The watcher's file
system events arrive on pool threads and only store the time of the latest one (`Interlocked`). The generator parses in parallel internally;
its warnings may arrive on its threads and are collected under a lock. A run blocks the editor for its length:
measured in the headless editor, about 0.5 s for the first run after an assembly (re)load (the generator and
`FSharp.Core` load and JIT-compile) and a few milliseconds warm (PL section 6).

## Hot reload

The generator, `FSharp.Core` and `System.CodeDom` load into the game's collectible load context with the game
assembly. Godot's reload after a rebuild unloads them cleanly (measured by `tests/Editor/HotReloadCheck`, PL
section 8). The plugin's menu entry is connected through a C# event, which Godot restores on reload; the check runs
it after the reload. A reload never calls `_ExitTree`; `QtnFileWatcher` disposes its file system watchers in
`ISerializationListener.OnBeforeSerialize`, so their directory handles close and no event reaches the old instance,
and creates new ones in `OnAfterDeserialize`. (They do not block the unload: a `FileSystemWatcher` holds itself only
weakly while it waits for events, and the hot-reload check also unloads cleanly without the disposal, measured by
I014; they would just live on until the GC collects them.) A change during the reload itself is seen with the next change, or by
`_Build()`. The check verifies that the watcher runs again after the reload.

## How to test

From the repository root, `dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip>`
runs them all, and `--suite <name>` added to it runs one (`tools/README.md`). The suites live in the development
project (`project/tests/`):

| Suite | Kind | Covers |
|---|---|---|
| `QtnCodeGenSuite` | headless runner | missing `Generated/` regenerates; unchanged input writes nothing (and the warm-run timing); added and deleted `.qtn`; a broken `.qtn` reports file, line and column and leaves `Generated/` untouched; semantic error; Unity kinds dropped; CRLF; a folder without `QuantumUser/Simulation` |
| `GeneratedFileWriterSuite` | headless runner | `.PartN` split, `FormerNames` rename, unchanged file untouched, orphan deleted, invalid output refused before any write |
| `CodeGenUpToDateSuite` | headless runner | the codegen writes and deletes nothing in `project/` and in `Templates/Game/` (Definition of Done 2) |
| `QuantumEditorPluginSuite` | headless editor | the menu entry and the watcher, their removal in `_ExitTree`, `_Build()` on the project, `false` when `_Build()`'s codegen changes files, Godot's C# plugin before ours, the `Sdk/` DLLs not locked by the loaded generator, `false` for a broken `.qtn`; a codegen run on the project between a scan thread's end and its join is rescanned after it (the file it wrote back is listed) |
| `QtnFileWatcherSuite` | headless editor | the run at `Start` regenerates a missing `Generated/`; a burst of edits runs once, and the files it writes start no run; an added and a deleted `.qtn`, and a folder moved out, add and remove types; a broken `.qtn` reports file and line and leaves `Generated/` untouched; nothing runs after `Stop()` |
| `HotReloadCheck` | headless editor | codegen, rebuild, Godot's reload: the old load context with the generator unloads, the watcher runs again |
| check step "import writes a missing asset index and Generated/" | headless editor import | a copy of the project without `Generated/` (and its index), with the built assembly: the import writes every generated file back, byte-identical |

Every file here is inside `#if TOOLS` (the `Debug` configuration only), so exports contain none of it.
