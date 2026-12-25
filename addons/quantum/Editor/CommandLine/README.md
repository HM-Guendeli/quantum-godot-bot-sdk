# Editor command line (`Editor/CommandLine/`)

Codegen and baking for CI, agents and scripts, in a headless editor, with an exit code. The editor's own triggers
(the codegen at load, after `.qtn` changes and before play; the bakes on save, before play, after a build and from the
menu) are unchanged; this is one more way in. User guide: `docs/guide/command-line.md`.

```bash
godot --headless --editor --path <game> -- --quantum-codegen                   # codegen, exit code
godot --headless --editor --path <game> -- --quantum-bake                      # codegen check, Bake All Scenes, exit code
```

`--editor` is required: only the editor loads the plugin.

| Type | Does |
|---|---|
| `QuantumEditorCommandLine` | A `[Tool]` node, child of `QuantumEditorPlugin`, created in `_EnterTree` (after the `.qtn` watcher started) only when the editor's arguments hold a `--quantum-` argument (`Create`). Waits until the editor is idle, runs, waits until idle again, prints one summary line and quits with `SuccessExitCode` (0) or `FailureExitCode` (1). |

## What it runs

- **Codegen.** The plugin's `QtnFileWatcher` runs the codegen when the plugin loads; the command line reports that run
  (`QtnFileWatcher.StartResult`) instead of running a second one, so its errors are printed once. A codegen error
  fails the run.
- **Bake** (`--quantum-bake`). Fails without baking when the codegen failed, or when it wrote or deleted generated
  files: the editor loaded the game's last build, which does not have them, so the bake would use the previous gameplay
  types. That is the rule of `_Build()` before play (`Editor/CodeGen/README.md`). Otherwise it runs "Bake All Scenes"
  (`QuantumEditorPlugin.BakeProjectScenes(all: true)`); a bake error fails the run.
- **Arguments.** `--quantum-` is reserved (the runtime's `QuantumCommandLine`): an unknown `--quantum-` argument in the
  editor is an error and fails the run, so a typo never leaves a headless editor running. `--quantum-codegen` with
  `--quantum-bake` is the same as `--quantum-bake`.

The summary line:

```text
Quantum: editor command line passed: Qtn CodeGen succeeded (<n> files written, <n> deleted), bake succeeded; exit code 0.
```

One build compiles current generated code only when `Generated/` was current before it; after a `.qtn` change the
sequence is: build, `--quantum-codegen`, build, `--quantum-bake`. There is no MSBuild codegen step: it would load the
F# generator and `FSharp.Core` into MSBuild's process, whose reused build nodes can keep `Sdk/Editor/Assemblies/` locked
(the addon upgrade swaps that folder), and it would need a second copy of the codegen's file writer in an inline task.

## Invariants

- Without a `--quantum-` argument nothing is created: the editor behaves as before.
- Nothing runs before the editor is idle: no scan (the first scan has listed and imported the files), no pending
  rescan, no pending index rebuild, for two frames in a row (as `tests/Template/TemplateBakeCheck.cs` waits). It quits
  only when idle again, after the rescan of the outputs the bake wrote, so no scan thread is aborted at exit.
- It quits with `SceneTree.Quit(code)`; it never drains the .NET finalizers (addon code, DEC-078). Godot then saves
  the script tabs an earlier editor session left open, reformatted
  (`docs/known-godot-issues/godot-headless-quit-resaves-open-scripts.md` in the Quantum Godot repository): the user
  guide says to run it on a checkout the editor window has not opened, or with the script tabs closed.
- A headless editor that cannot load the plugin (no successful build of the game) runs none of this and does not quit:
  build first, and give the CI step a timeout.

## Threads

Editor main thread: `Create` in the plugin's `_EnterTree`, the steps in `_Process`.

## How to test

`tools/check.cs` step group `CommandLine` (`--suite CommandLine`, also in the full run; `tools/README.md`): on a scratch
game from the addon and the game template, a changed `.qtn` and a new entity prototype scene that uses its new component: build,
`--quantum-codegen` (exit 0, `Generated/` has the new prototype), build, `--quantum-codegen --quantum-bake` (exit 0, the
index lists the new entity prototype); then a copied scene (GUID conflict): `--quantum-bake` exits 1 with only the GUID errors; then
a broken `.qtn`: `--quantum-codegen` exits 1 with only its parse error.
