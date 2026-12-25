# Quantum for Godot .NET (`addons/quantum`)

Runs the Photon Quantum 3.1 C# simulation inside Godot 4.7 .NET. The addon holds everything that does not change per
game: our C# code, the pinned Quantum release files and the MSBuild targets. It is replaced as a whole on update
(Project → Tools → Quantum → Upgrade Quantum from archive…, `Editor/Sdk/README.md`). The game owns its `.csproj`, its
gameplay code (`QuantumUser/`) and its gameplay project (`Quantum.Dotnet/`). Design:
`docs/architecture/project-layout.md` (PL) in the Quantum Godot repository.

## Layout

| Path | Content | Compiled into | `.gdignore` |
|---|---|---|---|
| `plugin.cfg` | Plugin entry, points at `Editor/QuantumEditorPlugin.cs`; its `version` (`3.1.1-preview`) is the addon's version, which the release stamps into its zip names | — | — |
| `CHANGELOG.md` | What changed in each addon version, newest first, in the style of Quantum's `Sdk/CHANGELOG.md` | — | — |
| `Runtime/` | Godot-facing runtime code: the `QuantumRuntime` autoload, the runner factory, runner and runner node (`Runtime/README.md`); `Runtime/Dispatch/` holds the callback and event dispatchers, `Runtime/Assets/` the `QuantumAsset` resource, its property codec and the `QuantumAssetIndex`, `Runtime/Views/` the entity views (`EntityViewManager`, `QuantumEntityView`), `Runtime/Authoring/` the scene authoring nodes and resources (`QuantumEntityPrototype`, `QuantumComponentList`), `Runtime/Online/` the online start (`QuantumNetworkCommunicator`, `QuantumServerSettings`, `QuantumOnline`), `Runtime/Stats/` the stats overlay and the `Quantum/...` monitors, `Runtime/State/` the game side of the "Quantum State" and "Quantum Frame Diff" panels (each with its `README.md`) | game | no |
| `Editor/` | Editor tooling, every file inside `#if TOOLS`; `QuantumEditorPlugin` is the one `[Tool] EditorPlugin`; `Editor/Sdk/` holds the addon upgrade, `Editor/CodeGen/` runs the `.qtn` code generator, `Editor/Assets/` builds the asset index and holds the inspector editors and the "Create New → Quantum Asset" menu, `Editor/Scripts/` the "Create New → Quantum Script" menu, `Editor/Baking/` bakes scenes, `Editor/Prototypes/` draws and edits the physics of entity prototypes in the 2D and 3D viewports, `Editor/Ragdolls/` builds ragdoll limbs from a skeleton ("Quantum → Build Ragdoll" in the Scene dock), `Editor/SceneTemplates/` the "Create New → Quantum Scene" menu of entity scene templates, `Editor/State/` the "Quantum State" bottom panel, which shows the running game's state, `Editor/FrameDiff/` the "Quantum Frame Diff" bottom panel, which shows the frame dumps of a checksum error side by side, `Editor/CommandLine/` the editor command line for CI (`--quantum-codegen`, `--quantum-bake`) (each with its `README.md`) | game, `Debug` only | no |
| `Simulation/` | Our Godot-free code: `Serialization/` (the session's JSON serializer), `Replay/` (the determinism harness's checksum matcher), each with its `README.md` | gameplay | yes |
| `Build/` | `Quantum.props`, `Quantum.Godot.targets`, `Quantum.Simulation.targets`; `GodotPackages.csproj` (setup) | — | yes |
| `Sdk/` | The pinned Quantum release subset, as shipped (`Sdk/build_info.txt`), and its manifest `Sdk/quantum-sdk.json` | partly | yes |
| `PhotonClient/` | The pinned non-Unity Photon Realtime client library 5.1.5: `Debug/PhotonClient.dll` and `Release/PhotonClient.dll`, taken byte for byte from Quantum's online standalone (DEC-043) and hashed in `Sdk/quantum-sdk.json`; the release's own build calls `UnityEngine` | referenced by the game | yes |
| `NUnit/` | `nunit.framework.dll` and `nunitlite.dll` 4.3.2 (`net6.0` builds, as shipped in the NuGet packages) and their `LICENSE.txt`, for the simulation tests (DEC-065) | referenced by the tests project | yes |
| `Templates/Game/` | The game's projects and the template game (a 2D and a 3D level, `Template/README.md` inside), copied once into a new game by its first build | — | yes |

`Sdk/` keeps the release's package paths: `Simulation/` (merged simulation source, compiled into the gameplay
assembly), `Lib/{Debug,Release}` (`Quantum.Engine`, `Quantum.Log`), `Editor/Assemblies/` (the `.qtn` code generator),
`Editor/Dotnet/` (the release's project templates), `Runtime/Realtime/Code/` (Photon Realtime, compiled into the game
assembly), `Tests/Runtime/`, `docs/` (the offline manual), `AGENTS.md`, `CHANGELOG.md`, licence and notices. Nothing in
`Sdk/` is edited. `Sdk/.editorconfig` silences the two warnings the shipped sources raise (CS1574, CS0649) for files
under `Sdk/` only. `Sdk/quantum-sdk.json` records the release and the SHA-256 of every file in `Sdk/` and
`PhotonClient/`, which the update keeps. A new release comes with a new addon; in this repository, `Sdk/` is updated
by the build tool `tools/sdk-update.cs` (`tools/Sdk/README.md`), never by copying files by hand.

## Build targets and configurations

The game `.csproj` imports `Build/Quantum.Godot.targets`; the gameplay project's `.csproj.include` imports
`Build/Quantum.Simulation.targets`; both import `Build/Quantum.props`.

- `Quantum.props`: `QuantumAddonDir`, `QuantumSdkDir`, `QuantumLibConfiguration`, `QuantumLibDir` and
  `QuantumPhotonClientDir` (`PhotonClient/Debug/` or `PhotonClient/Release/`, like the engine); turns NuGet's
  audit off, which would contact every configured feed on restore.
- `Quantum.Godot.targets`: the `ProjectReference` to `$(QuantumSimulationProject)` (default
  `Quantum.Dotnet/Quantum.Simulation.Dotnet/Quantum.Simulation.Dotnet.csproj`), references to `Quantum.Engine`,
  `Quantum.Log` and `PhotonClient`, the Photon Realtime sources (`Sdk/Runtime/Realtime/Code/*.cs`, compiled into the
  game assembly with no Realtime defines), in `Debug` the code generator references (`Quantum.CodeGen.Qtn`,
  `FSharp.Core`, `System.CodeDom`), the exclusion of `QuantumUser/`, `Quantum.Dotnet/` and the addon's `Simulation/`, `Sdk/` and `Templates/` from the
  game assembly, `AllowUnsafeBlocks` (Quantum's view code reads components through pointers; a game that wants it
  off sets it to `false` after the import), and `QuantumCheckSetup`, which stops the build with the fix when the game
  does not target `net10.0` on every platform (a separate message for Godot's `net9.0` Android line). When the
  gameplay project is missing, it copies the files of `Templates/Game/` that the game folder does not have yet (never
  over an existing file), lists the gameplay and tests projects in `<Game>.sln` next to the `.csproj` (so IDEs open
  them; ExportDebug builds them as Debug, ExportRelease as Release) and stops with "Build again" (first install,
  DEC-150); when nothing was missing (a
  `QuantumSimulationProject` that does not exist), it names that setting.
- `Quantum.Simulation.targets`: compiles `Sdk/Simulation/*.cs` and `Simulation/**/*.cs` into the gameplay assembly.

| Godot configuration | Used for | Engine DLLs | `PhotonClient.dll` | `TOOLS`, editor code |
|---|---|---|---|---|
| `Debug` | Editor, play in editor, headless tests | `Sdk/Lib/Debug` | `PhotonClient/Debug` | yes |
| `ExportDebug` | Debug export | `Sdk/Lib/Debug` | `PhotonClient/Debug` | no |
| `ExportRelease` | Release export | `Sdk/Lib/Release` | `PhotonClient/Release` | no |

## Setup (once per machine)

Godot.NET.Sdk and its packages ship inside the Godot editor download, in `GodotSharp/Tools/nupkgs`. Godot 4.1 and
later no longer register that folder, and nothing is ever downloaded from a package feed, so seed the NuGet package
cache from it once, from the game folder:

```bash
dotnet restore addons/quantum/Build/GodotPackages.csproj --source "<Godot editor folder>/GodotSharp/Tools/nupkgs"
```

From then on every restore is served from the cache, offline; the NuGet configuration is not changed. The restore
leaves `addons/quantum/Build/obj/`, which may be deleted. A new Godot
version needs the command again, with `GodotPackagesVersion` in `GodotPackages.csproj` and the version in the game
`.csproj` updated to it.

## Install into a game

1. Copy `addons/quantum/` into the game. A `.gitignore` that ignores `Debug/`, `Release/` or `*.pdb` must re-include
   `addons/quantum/Sdk/Lib/` and `addons/quantum/PhotonClient/`, which hold the engine and Photon client builds.
2. Edit the game `.csproj` Godot created: `<TargetFramework>net10.0</TargetFramework>`, delete the second
   `<TargetFramework>` line (`net9.0` under an Android condition; `net10.0` meets Godot's Android minimum) and, before
   `</Project>`, add `<Import Project="addons/quantum/Build/Quantum.Godot.targets" />`.
3. Build twice. The first build copies the files of `addons/quantum/Templates/Game/` that the game folder does not
   have yet, never over an existing file, and stops with "Build again" (DEC-150): `Quantum.Dotnet/` (gameplay project
   and its `.csproj.include`, the tests project, hidden from Godot by `.gdignore`),
   `QuantumUser/Simulation/User/*.User.cs`, `QuantumUser/Simulation/Generated/` and the template game: its gameplay in
   `QuantumUser/Simulation/Template/`, its tests in the tests project's `Template/`, `QuantumUser/Resources/` (the
   `SimulationConfig` and the character controller configs it names), the asset index
   `QuantumUser/QuantumAssetIndex.tres` with the bake outputs `QuantumUser/Baked/` and `Template/` (assets, view
   scenes and coin entity prototype scenes, `Level2D.tscn`, `Level3D.tscn`; see `Template/README.md`). It also adds
   `Quantum.Simulation.Dotnet` and `Quantum.Simulation.Dotnet.Tests` to the game's `.sln`. The second build compiles.
4. Enable the plugin (Project Settings, Plugins). Enabling it registers the `QuantumRuntime` autoload
   (`res://addons/quantum/Runtime/QuantumRuntime.cs`), which every session needs; disabling it removes the autoload.
   While it is loaded, the plugin also lists the project setting `quantum/2d/pixels_per_unit` (Project Settings,
   Quantum → 2D; default 100), the scale of 2D views and baking (`Runtime/README.md`, "Coordinates"); it is saved
   to `project.godot` only when changed.

Keep the game's `.sln` next to the `.csproj`. Godot's "Create C# solution" menu entry, and creating a C# script while
the `.sln` or the `.csproj` is missing, write a new `.csproj` and drop the `<Import>`; the build then fails with
missing Quantum types. An editor upgrade of the `Godot.NET.Sdk` version keeps the line.

`QuantumUser/Simulation/Generated/` holds the code generator's output for the template's `.qtn`; commit it with the
game. Without it the project still compiles only without `.qtn` types (the release's merged source carries stubs for
the generated partials), and then `Input.MAX_COUNT` stays 0 and no session or `FrameEmulator` accepts a player. Add
`.qtn` files and gameplay systems under `QuantumUser/Simulation/`; the editor's code generation regenerates
`Generated/` from them (below).

**The template game** (`Templates/Game/Template/README.md`): two local players move characters and collect coins in a 2D
and a 3D level, each a Quantum map built in Godot: static walls the characters collide with, two linked teleport pads
placed as map entities, and coins created from an entity prototype scene. Open `Template/Level2D.tscn` or `Template/Level3D.tscn`
and run it (F6); player 1 moves with W, A, S, D, player 2 with the arrow keys, read as physical keys, so the game's
`project.godot` needs no input action. The template ships its asset index and its bake outputs (`QuantumUser/Baked/`:
the maps, the 3D level's mesh data, the coin entity prototype scenes); the first play rebakes the scenes once, because a new game has no
bake times yet (they are per machine, in `.godot/`), and leaves the index and the outputs unchanged. To start your own
game, replace `Template/`, `QuantumUser/Simulation/Template/` and
`Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests/Template/`.

## Code generation

The release's `.qtn` code generator runs inside the editor (`Editor/CodeGen/README.md`): "Project → Tools → Quantum →
Run Qtn CodeGen", automatically when the plugin loads and after each burst of `.qtn` changes (`QtnFileWatcher`,
DEC-107), and before play, which a `.qtn` error cancels. It reads every `*.qtn` under
`QuantumUser/` and updates `QuantumUser/Simulation/Generated/`: only files whose content changed are written, files no
longer generated are deleted, and on an error nothing is written. Errors and warnings appear in the Output panel as
`path(line,column): error: message`. Commit `Generated/` with the game.

The generator writes CRLF line endings on every OS; Godot writes its own text files (`.tres`, `.tscn`, `project.godot`,
`.import`, `.uid`, `.cfg`) with LF. Pin both in the game's `.gitattributes`, so every checkout has the bytes the
generator and Godot write: an unchanged `.qtn` set rewrites nothing, and an editor save never flips a file's line
endings:

```gitattributes
*.tres text eol=lf
*.tscn text eol=lf
*.godot text eol=lf
*.import text eol=lf
*.uid text eol=lf
*.cfg text eol=lf
/QuantumUser/Simulation/Generated/*.cs text eol=crlf
```

## Baking

Scenes bake into the asset index `QuantumUser/QuantumAssetIndex.tres` and, from M2, into output files in
`QuantumUser/Baked/` (`Editor/Baking/README.md`). In M1 a scene whose root is a `QuantumEntityView`, or has one as a
direct child, is registered as a view, so an entity whose `View.Current` names the view's GUID gets an instance of it.
Saving a scene bakes it and gives its views their GUIDs; play bakes the scenes whose files, dependencies or
`quantum/2d/pixels_per_unit` changed since; "Project → Tools → Quantum → Bake Current Scene / Bake All Scenes" bake by
hand. A bake error, such as a view GUID that another scene uses (a copied scene: press "New" on its GUID), is printed
in the Output panel and cancels play. Commit the index and `Baked/` with the game.

For CI, a headless editor generates code and bakes from the command line and quits with an exit code, 0 or 1 on an
error (`Editor/CommandLine/README.md`): `godot --headless --editor --path . -- --quantum-codegen`, then, after a build,
`-- --quantum-bake`.

An entity's collider, body and physics callbacks are set on its `QuantumEntityPrototype` node, in the inspector groups
`PhysicsCollider3D`, `PhysicsBody3D` and `PhysicsCallbacks3D` (the `2D` ones under a `Node2D`), as Unity's prototype
component has them; the bake scales the shapes with the entity node's scale. The viewports draw the colliders and the
center of mass, with handles on the selected entity node (`Runtime/Authoring/README.md`, `Editor/Prototypes/README.md`).

## Simulation tests

`Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests` is the release's tests template with NUnit vendored instead of package
references: it references `addons/quantum/NUnit/*.dll` as files and is a console program that runs every NUnit test of
its folder, and the release's own tests in `Sdk/Tests/`, with NUnitLite. No package is restored, and there is no
`dotnet test` (DEC-064, DEC-065). From the game folder:

```bash
dotnet run --project Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests              # exit code = number of failed tests
dotnet run --project Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests -- --help    # NUnitLite options, e.g. --where
```

Write tests with `Quantum.Testing.FrameEmulator` (`Sdk/AGENTS.md`). Inside `namespace Quantum`, alias NUnit's assert
(`using Assert = NUnit.Framework.Assert;`), because `Quantum.Assert` hides it. The tests need `Generated/` (above):
without it they fail with "Invalid player count 1".

Quantum's log goes to the test output, and a test fails on any `Log.Error` or `Log.Exception` it did not announce
(`Log/QuantumTestLog.cs`, set up in `Program.cs`). A session logs exceptions from systems and keeps simulating, so this
is what makes a throwing system fail a session test. A test that makes Quantum log an error on purpose announces it
first; one announcement excuses one error whose text contains the given text, and an announcement never logged fails
the test:

```csharp
QuantumTestLog.ExpectError("Failed to add player");
```

`Program.cs` also initializes Quantum's static type registry (`Frame.InitStatic()`) before the first test, so a test
that builds prototypes before its first `Frame` passes alone and in any order.

Keep `Program.cs` and `Log/` as the template has them. Updating NUnit is a deliberate, reviewed replacement of the files
in `NUnit/`.

## How to test

From the folder holding the game (`project/` in the Quantum Godot repository):

```bash
dotnet build Quantum.Godot.csproj                      # Debug: 0 warnings
dotnet build Quantum.Godot.csproj -c ExportRelease     # links Sdk/Lib/Release: 0 warnings
dotnet build Quantum.Dotnet/Quantum.Simulation.Dotnet/Quantum.Simulation.Dotnet.csproj
dotnet run --project Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests   # simulation tests (see above)
dotnet msbuild Quantum.Godot.csproj -getItem:Compile   # only the game's and the addon's Godot-facing sources
<godot>_console.exe --headless --editor --import --path .
<godot>_console.exe --headless --editor --path . --quit-after 300   # plugin loads, no ERROR: line
```

In the Quantum Godot repository, never run the two Godot lines yourself: they write the project's user data into
the per-user Godot folders. `tools/check.cs` runs all of this and the headless test suites with its own
self-contained Godot, whose data stays inside the repository; `--suite <name>` runs one suite (`tools/README.md`).

Threading: the targets run in MSBuild only; `QuantumEditorPlugin` and the code generation run on the editor main
thread.
