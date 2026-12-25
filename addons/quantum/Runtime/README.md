# Session runtime (`Runtime/`)

Runs a Quantum session inside Godot: a runner that Godot's main thread pumps from a node, created and started with the
same calls as in Quantum's Unity integration (`QuantumRunner.StartGameAsync`, `Init*`). It is a port of Unity's thin
runner layer without its registry, gizmos and default fallbacks. Quantum's `SessionRunner`, `QuantumGame` and
dispatchers run unchanged. Design: `docs/architecture/session-runtime.md` (SR) in the Quantum Godot repository.
`Dispatch/` holds the callback and event dispatchers, `Assets/` the `QuantumAsset` resource, its property codec and
the asset database `QuantumAssetDB` (each with its own `README.md`), `Views/` the entity views (`EntityViewManager`,
`QuantumEntityView`, `IEntityViewListener`; its own `README.md`), `Authoring/` the scene authoring nodes
(`QuantumMap`; its own `README.md`), `Online/` the online start (`QuantumNetworkCommunicator`, `QuantumServerSettings`,
`QuantumOnline.ConnectAndStartAsync`, `QuantumCommandLine`; its own `README.md`), `Stats/` the stats overlay
`QuantumStats.tscn` and the `Quantum/...` monitors `QuantumMonitors` (its own `README.md`), `State/` the game side of the
editor's "Quantum State" panel (`QuantumStateResponder`) and of its "Quantum Frame Diff" panel (`QuantumFrameDumpSender`; its own `README.md`).

| Class | Does |
|---|---|
| `QuantumRuntime` | The autoload (`res://addons/quantum/Runtime/QuantumRuntime.cs`, registered when the Quantum plugin is enabled). `_EnterTree`: subscribes `StartRecordingHandler` (`Simulation/Replay/`) to `QuantumCallback.Dispatcher`, so every runner records what its `RecordingFlags` ask for; back in the tree after `_ExitTree`, gives Realtime a new `AsyncConfig.Global` with a fresh quit token. `_Ready`: sets `Instance`, creates the one main-thread `TaskFactory`, sets Photon Realtime's `AsyncConfig.Global` to a new config with that factory and a quit token ([Photon Realtime](#photon-realtime)), routes Quantum's and Realtime's logs to Godot; under a debugger (`EngineDebugger.IsActive()`), `_EnterTree` registers the state inspector's `QuantumStateResponder` and the frame diff's `QuantumFrameDumpSender` (`State/README.md`) and `_ExitTree` removes them. `_Process`: removes dead listeners from `QuantumCallback.Dispatcher` and `QuantumEvent.Dispatcher` and services `QuantumAssetDB.Global` (`UpdateGlobal`). `_ExitTree`: cancels the quit token, then shuts down every runner still running, unsubscribes the handler, then disposes `QuantumAssetDB.Global`. Parent of every runner node. |
| `GodotLogStream` (internal) | Quantum `LogStream`: info to `GD.Print`, warnings to `GD.PushWarning`, errors and exceptions to `GD.PushError`. |
| `GodotRunnerFactory` | `IRunnerFactory` (derives from `DotNetRunnerFactory`): `CreateTaskFactory` is `QuantumRuntime.TaskFactory`, the same object as `AsyncConfig.Global.TaskFactory`; `CreateRunner` creates a `QuantumRunner` and its node under `QuantumRuntime`; `UpdateDB` is `QuantumAssetDB.UpdateGlobal`, which `Service()` calls after every session update; `CreateTaskRunner()` is the one place that names the task runner (`DotNetTaskRunner` for now, DEC-059). |
| `QuantumRunner` | `SessionRunner` with `Game`, `Node`, `Default` (the first running runner), `NetworkClient` (the communicator's Realtime client online, otherwise `null`, Unity's property), `StartGame` (replays, tests) and `StartGameAsync` (local and online play). Disposes its node's monitors and frees the node when it shuts down. |
| `QuantumRunnerNode` | Pumps one runner from `_Process` with `ProcessMode.Always`: `Service()` for `SimulationUpdateTime.Default`, `Service(step)` for the engine time sources ([Delta time](#delta-time)). In debug builds it creates the runner's `QuantumMonitors` in the first frame the runner runs and samples them after each `Service()` (`Stats/README.md`). |
| `QuantumRunnerExtensions` | `Init`, `InitForLocal`, `InitForMultiplayer` (online: client id and a `QuantumNetworkCommunicator`, `Online/README.md`), `InitForReplay`: fill `SessionRunner.Arguments`; without a resource manager of the caller's, the session uses `QuantumAssetDB.Global`. |
| `QuantumSessionStarter` | `[Tool, GlobalClass] Node, ISerializationListener`, Unity's `QuantumRunnerLocalDebug`: a scene node that starts a local session, or an online one with `--quantum-online` ([The session starter](#the-session-starter)). |
| `QuantumSessionConfig` | `[Tool, GlobalClass] Resource, ISerializationListener`, Unity's `QuantumDeterministicSessionConfigAsset`: one `DeterministicSessionConfig` (`Config`) as codec properties `Config/...`, embedded in the starter's scene or a shared `.tres` ([The session starter](#the-session-starter)). |
| `QuantumSessionConfigs` | Static: `WithDerivedValues(config)`, a copy of a session config with the values Unity derives when it loads a session config asset, and `CalculateHardToleranceFrames` ([The session starter](#the-session-starter)). |
| `QuantumMapLoader` | `[GlobalClass] Node`, Unity's `AutoLoadSceneFromMap`: loads the level of the verified frame's map on a thread and swaps it in ([Map loader](#map-loader)). Opt-in. |
| `QuantumSessionStarterValues` (internal) | The starter's stored values as one codec root: `RuntimeConfig`, `Players`. |
| `GodotSpace` | Static: the one conversion between Godot and Quantum coordinates, for views, baker and prediction areas ([Coordinates](#coordinates)). |

## Usage

In a scene, add a `QuantumSessionStarter` node and set its values in the inspector ([The session starter](#the-session-starter)).
In code:

```csharp
var arguments = new SessionRunner.Arguments { DeltaTimeType = SimulationUpdateTime.EngineDeltaTime };
arguments.InitForLocal(runtimeConfig, sessionConfig);   // assets from the game's .tres files; or pass a resource manager
QuantumCallback.Subscribe(this, (CallbackGameStarted c) => ...);   // before the call: in a local session it fires before the await returns
var runner = await QuantumRunner.StartGameAsync(arguments);
// Here State is already Running: adding players is safe.
runner.Game.AddPlayer(0, new RuntimePlayer());
...
runner.Shutdown();   // also from inside a callback: completes after that Service() call
```

`Init(runtimeConfig, sessionConfig, resourceManager = null)` sets a new `QuantumStandardJsonSerializer`, both global
dispatchers, the resource manager (`QuantumAssetDB.Global` when it is `null`), `GodotRunnerFactory.Default`,
`GodotRunnerFactory.CreateTaskRunner()`, `PlayerCount = Input.MAX_COUNT` and both configs. It never enables legacy frame copies (DEC-021) and, unlike Unity,
never searches the scene for a map or loads default configs: the caller passes complete configs, and
`Arguments.Validate()` reports what is missing at start. The runner never disposes the resource manager:
`QuantumAssetDB.Global` outlives runners and `QuantumRuntime` disposes it at quit; a caller's own one is the caller's.
The first `Init` without one creates `Global` from the asset index, so call it on the main thread.
`InitForReplay(replayFile, resourceManager = null, useReplayAssets = false)` uses the replay's copy of the asset
database only when asked (Unity always does when one is present), so a replay can check the game's own assets; that
copy is disposed when the runner shuts down.

`Arguments.RecordingFlags` work as in Unity: `StartRecordingHandler`, which `QuantumRuntime` subscribes, starts the
input recording (on a resync from the next verified frame) and the checksum recording (with `ChecksumInterval > 0`)
when the game starts, so `Game.GetRecordedReplay(includeChecksums: true)` needs no manual start.

### Delta time

`Arguments.DeltaTimeType` picks what `Service` is called with each frame (Unity's `QuantumRunner.Update`):

| `SimulationUpdateTime` | `Service` with | Time scale | Long frame (debugger break) |
|---|---|---|---|
| `Default` | nothing: Quantum's own stopwatch | ignored | caught up |
| `EngineDeltaTime` | Godot's process delta | applies | capped by Godot |
| `EngineUnscaledDeltaTime` | the real time since the node's previous frame (`Time.GetTicksUsec`) | ignored | caught up |
| `EngineUnscaledCappedDeltaTime` | the same, capped at `Engine.MaxPhysicsStepsPerFrame / Engine.PhysicsTicksPerSecond` | ignored | capped |

Godot caps its process delta at `MaxPhysicsStepsPerFrame / PhysicsTicksPerSecond` (times the time scale), as Unity
caps `Time.deltaTime` at `Time.maximumDeltaTime`; the capped mode applies the same cap to the real time. Godot has no
unscaled delta, so the unscaled modes measure the real time, as Godot's documentation advises for real-world time; they
also advance at `Engine.TimeScale` 0, where `EngineDeltaTime` stands still.

### The session starter

`QuantumSessionStarter` stores the `RuntimeConfig` and the local `RuntimePlayer`s as asset codec properties
(`RuntimeConfig/...`, `Players/count`, `Players/<i>/...`), one line per value in the scene, edited in the inspector;
`DeltaTimeType` (default `EngineDeltaTime`) and `RecordingFlags` are exported properties, and so are `Map`, the level's
`QuantumMap` node (SR open point 3), `ServerSettings` and `SessionConfig`. A value the codec does not accept is kept
verbatim and written back, as `QuantumAsset` does, and the values survive an editor assembly reload.

`SessionConfig` is a `QuantumSessionConfig` resource, as Unity's starter takes a `QuantumDeterministicSessionConfigAsset`.
Godot's resource picker gives both uses: **New QuantumSessionConfig** embeds it in the scene, and the inspector edits it
right there; a config saved as a `.tres` (or created with **Create New > Resource**) is referenced, and several levels
share it. It stores its `DeterministicSessionConfig` as codec properties under `Config/` (Unity's field name), keeps
values the codec refuses verbatim and survives a reload, as the starter does. Without a config the session uses
Quantum's defaults (`new DeterministicSessionConfig()`), as Unity's starter falls back to its default config. Outside
the editor and without `--quantum-online`, `_Ready` copies the runtime config (through the serializer), sets its `Map` to the map node's `MapGuid` when
`Map` is set (otherwise the stored `RuntimeConfig/Map` is used, as in M1), calls `InitForLocal` with the global asset
database, sets `PlayerCount` from the session config when it is above 0 (otherwise `Init`'s `Input.MAX_COUNT` stays),
fails the start when `Map` is set and the database does not list its GUID as a `Map` (the level is not baked; the
message names the level's scene and says to bake it), awaits `StartGameAsync` and calls
`Game.AddPlayer(slot, player)` for each local player. `Runner` is the runner it started. `_ExitTree` shuts that runner
down, or cancels the start while it is pending (`Arguments.CancellationToken`). In the editor the starter starts
nothing. When a runner already runs (`QuantumRunner.Default`, for example one a menu started before it loaded the
level), `_Ready` logs that once (`Log.Info`) and starts nothing, as Unity's starter
(`QuantumRunnerLocalDebug.cs:108-114`); `Runner` stays null, so leaving the tree leaves that runner alone.

Each start uses a copy of the session config with the values Unity derives when it loads a session config asset
(`QuantumSessionConfigs.WithDerivedValues`, Unity's `QuantumDeterministicSessionConfigAsset.OnAfterDeserialize`):
`InputDelayMin` at most `UpdateFPS`, `TimeScalePingMax` at least `TimeScalePingMin + 1`, `InputDelayMax = UpdateFPS`
and `InputHardTolerance = max(0, ceil((InputDelayPingStart / 2 + 30) / (1000 / UpdateFPS)) + 2 - InputDelayMin)`.
Unity's `OverrideHardTolerance` is left out. The stored values are not changed; `Config/InputDelayMax` and
`Config/InputHardTolerance` are read-only in the inspector, as in Unity's.

Before it starts, `_Ready` reads the command line (`QuantumCommandLine`, `Online/README.md`); an invalid `--quantum-*` argument
fails the start. The local players are the first `--quantum-local-players` entries of `Players` (more than it holds is
an error that names both numbers); without the argument all of them locally and the first one online. With
`--quantum-online` it calls `QuantumOnline.ConnectAndStartAsync` with `[Export] ServerSettings` (a
`QuantumServerSettings`; none is an error that names it), the same runtime and session config copies, `DeltaTimeType`,
`RecordingFlags` and cancellation token, `GetRoomName()`, the client id and the local players, and logs the room. Online
the session has `Input.MAX_COUNT` player slots (`InitForMultiplayer`); `SessionConfig.PlayerCount` applies locally
only. The online start shares the rules of the local one: nothing starts while a runner runs, leaving the tree cancels
the start (and matchmaking) or shuts the runner down, a failed start is logged once.

A failed start is logged once and never escapes the start task `_Ready` begins (an exception escaping an `async void`
method would only become a Godot error line). Quantum completes the start task from inside
the runner's update, before the runner has finished shutting down, so the starter yields once and then logs the
exception, unless the runner's `Service()` threw (Quantum logged it; `QuantumRunner.ServiceFailed`), the starter
cancelled the start or the runner was shut down on purpose.

### Map loader

`QuantumMapLoader` loads the level of the map the game's verified frame plays, the counterpart of Unity's
`AutoLoadSceneFromMap` in its one-scene-at-a-time form (`QuantumCallbackHandler_UnityCallbacks.UpdateLoading`). It is
opt-in: add one to the game's persistent scene (the one that holds the `EntityViewManager` and stays while maps change)
and it observes a game as the view manager does: the first that raises `CallbackGameInit` while it has none, or, when it
enters the tree after the start, `QuantumRunner.Default`'s game. Without it nothing loads levels, and the game puts them
in the tree itself. Unity's `SimulationConfig.AutoLoadSceneFromMap` is not read: its default is on, and a Godot level
often holds the session starter, which ends the session when it leaves the tree.

On each `CallbackUpdateView` of its game it reads the verified frame's map (for a `DynamicMap`, its source map); a
predicted map change, which may still roll back, never loads or frees anything. When that map changes:

- a `QuantumMap` for the map is already in the tree (a level the game added, such as the scene with the starter): it is
  used, nothing is loaded, and the level the loader loaded before is freed;
- otherwise the level scene comes from the asset index (`QuantumAssetDB.TryGetLevelScene`: the baked scene whose outputs
  hold the map), never from simulation data, and loads on a thread (`ResourceLoader.LoadThreadedRequest`, past Godot's
  cache, DEC-134). Once loaded, still for the verified frame's map, the loader instantiates it as its child, disposes
  the scene, frees the level it loaded before and emits `LevelLoaded(level)`, all in one update, so there is no frame
  without a level. A load whose map the verified frame no longer plays is dropped and the new map handled; a map change
  while a load runs waits for that load, as Unity's coroutine does.

The loader frees only levels it loaded (`Level`), also when the game is destroyed or the loader leaves the tree; a
load still running then is waited for and dropped. `IsLoading` tells whether a load runs. A loaded level should not
hold its own `EntityViewManager` (it would observe the same game); a starter in it starts nothing while a runner runs.
Errors, logged once per map: a map without a level scene in the index (`NoLevelSceneMessage`), a scene that does not
load (`LevelNotLoadedMessage`), a loaded level without a `QuantumMap` for the map (`NoMapInLevelMessage`). The view
manager leaves a missing level of a game a loader observes to the loader (`QuantumMapLoader.Observes(game)`), so it logs
nothing while a load runs. Main thread, inside `Service()`.

### Coordinates

`GodotSpace` converts poses between Godot and Quantum (DEC-055, R006 F2); the views, the baker and the prediction areas
(`Culling/README.md`) use it, so baked data, views and areas agree.

| | Godot → Quantum (edit time) | Quantum → Godot |
|---|---|---|
| 3D position | `ToQuantum(Vector3)`: component by component | `ToGodot(FPVector3)` |
| 3D rotation | `ToQuantum(Quaternion)`: component by component | `ToGodot(FPQuaternion)`: not normalized |
| 2D position | `ToQuantum2D(Vector2)`: `(x, −y) / PixelsPerUnit` | `ToGodot2D(FPVector2)`: `(x, −y) · PixelsPerUnit` |
| 2D angle | `ToQuantumAngle2D(float)`: negated | `ToGodotAngle2D(FP)`: negated |
| 2D length | `ToQuantumLength2D(float)`: `/ PixelsPerUnit` | — |
| 2D direction | `ToQuantumDirection2D(Vector2)`: `(x, −y)`, not scaled (a unit vector stays one) | — |
| 3D transform | `ToQuantum(Transform3D)`: an `FPMatrix4x4` with the basis columns and the origin (mesh vertices) | — |

`ToQuantum2D(Vector2, FP)` and `ToQuantumLength2D(float, FP)` take the pixels per unit instead of using
`PixelsPerUnit`: the baker converts with the value it reads from the setting at bake time and records (DEC-099).

3D maps one to one: Godot and Quantum quaternions use the same convention, and Quantum's forward `(0, 0, 1)` is
Godot's `Vector3.ModelFront` (a Godot `Camera3D` looks along −Z, imported models face +Z). 2D maps Godot's pixels with
y down and clockwise angles to Quantum units with y up and counter-clockwise angles, so Quantum's 2D defaults (gravity
−y, the character controller) keep their meaning. Godot values become `FP` with `FP.FromFloat_UNSAFE`, as Unity's
baker converts: edit time only, never inside the simulation. A 3D rotation for a `Transform3DPrototype` is
`ToQuantum(q).AsEuler`, which round-trips to within 3 raw units of the quaternion dot product.

`PixelsPerUnit` (`FP`) is the project setting `quantum/2d/pixels_per_unit` (`GodotSpace.PixelsPerUnitSetting`,
default 100), read once, at first use. The editor plugin lists it with its range (0.01 to 10000) whenever it loads;
Godot writes it to `project.godot` only when it differs from the default, and an exported game without it uses 100. A
value outside the range is logged once (`Log.Error`) and the default is used. Pure functions otherwise; any thread.

## Invariants

- Code after `await StartGameAsync(...)` runs inside `Service()` with `State == Running`, as in Unity (R009 F2; since
  3.1.1 stable 2333 the state is set before the start task completes). `Shutdown()` there ends the runner at once
  (earlier releases set the state back to `Running`:
  `docs/upstream-reports/quantum-sessionrunner-shutdown-in-start-continuation.md` in the Quantum Godot repository). A
  pending start is cancelled with `Arguments.CancellationToken`, as the starter does. In a local session
  `CallbackGameStarted` fires earlier, in the first `Service()`'s `Session.Update`
  (`Sdk/Simulation/QuantumSimulationCore.cs:8990`, then `OnGameStart` at `:4545`); the start task completes at the start
  of the next `Service()` (`:8963-8975`). Subscribe to it before calling `StartGameAsync`.
- The runner is created on the main thread: `StartAsync` runs `CreateRunner` on `QuantumRuntime.TaskFactory`.
  `CreateTaskFactory` never returns `null`; without the autoload it throws with the fix, because Quantum would move the
  creation to the thread pool.
- The runner node is a child of `QuantumRuntime`, so a scene change does not end a session; pumping starts at
  `CreateRunner`, while `StartGameAsync` is still pending.
- The runner node processes while the tree is paused. Listeners subscribed "only while processing" (the default) are
  still skipped while paused (DEC-069).
- A `DeltaTimeType` that is not a `SimulationUpdateTime` value is rejected: `CreateRunner` throws a
  `NotSupportedException`; set after the start, the runner logs the same message and shuts down with
  `ShutdownCause.Error`.
- Exceptions of systems, callbacks and event handlers are caught and logged by `QuantumGame` (`## Simulation Code Threw
  Exception ##`), and the session goes on, as in Unity. An exception that escapes the session update (for example a
  `SimulationConfig` missing from the resource manager) is logged by `Service()`, which shuts the runner down with
  `ShutdownCause.Error` and rethrows; the node catches it, marks the runner (`ServiceFailed`), stops pumping and does
  not log it again.
- `Frames.Verified` and `Frames.Predicted` are re-assigned after every update and are `null` after shutdown: read them
  in callbacks or `_Process`, never keep them.
- Quantum's log level: `Info` in debug builds, `Warn` in release builds. A game that wants other settings calls
  `Log.Initialize` again after the autoload's `_Ready`.
- `AsyncConfig.Global` is set in the autoload's `_Ready`, before any Realtime call; code that uses Realtime runs after
  it (an autoload listed before `QuantumRuntime` must not). Its factory is `QuantumRuntime.TaskFactory`; a game that
  changes other settings (`OperationTimeoutSec`, for example) changes them on that object and keeps the factory and
  the token.
- Realtime's `ListenWait<T>()` always throws (`docs/upstream-reports/quantum-realtime-yieldlistener-null.md`); use
  `Listen` or `ListenManual`.

## Photon Realtime

Realtime is the release's 5.1.21 source (`Sdk/Runtime/Realtime/Code/`), compiled into the game assembly with no
Realtime defines, against the pinned non-Unity `PhotonClient.dll` 5.1.5 in `PhotonClient/` (DEC-043; the release's own
build calls `UnityEngine` and throws on CoreCLR, `docs/upstream-reports/quantum-photonclient-unity-build.md`). The
transports are the library defaults (`SocketUdp`, `SocketTcp`, `PhotonClientWebSocket` for WS and WSS); there is no
network thread of ours.

`QuantumRuntime._Ready` sets `AsyncConfig.Global = new AsyncConfig { TaskFactory = QuantumRuntime.TaskFactory,
CancellationToken = <quit token> }`, Unity's `AsyncSetup.Startup()` without Unity (DEC-042, DEC-052). Every Realtime
async operation then runs its service task, its callbacks (`StateChanged`, the `CallbackMessage` handlers, events,
operation responses) and its `await` continuations in Godot's continuation drain on the main thread, for UDP, TCP and
WSS; with the default config they would run on thread-pool threads and race the session. The library's socket threads
only queue incoming data. `_ExitTree` cancels the token before it shuts runners down: Realtime's service tasks,
which link it, stop calling `Service()` at quit.

Realtime's `Log` goes to Godot: `Log.Error` and `Log.Exception` (message, then the exception) to `GD.PushError`,
`Log.Warn` to `GD.PushWarning`, `Log.Info` and `Log.Debug` to `GD.Print`. Most lines come from `Service()` on the main
thread; the connection handler's timer logs from its own thread, which is safe because Godot's print and error
functions are thread-safe. Without the routing Realtime writes to stdout, which misses Godot's log file. `Warn`, `Info`
and `Debug` calls are compiled only with `DEBUG` (Realtime's `[Conditional]`), so release exports log Realtime errors
only. How much each client logs is `AppSettings.ClientLogging` and `NetworkLogging` (defaults `Warning` and `Error`).

## Threading

Main thread only (DEC-020). `Service()` runs in the runner node's `_Process`; `CreateRunner`, the rest of `StartAsync`
and `ShutdownAsync` run in Godot's continuation drain after `_Process` (R009 F1), as do Realtime's callbacks, service
task and continuations ([Photon Realtime](#photon-realtime)). Threaded systems run on the task
runner's threads, never call Godot, and may log: `GodotLogStream` is called from any thread, and Godot's print and
error functions are thread-safe; so are Realtime's log delegates. Their asset requests wait for the main thread, which loads the file between task
slices (`Assets/README.md`, "The loader").
`QuantumMapLoader` reads the level scene on Godot's loader thread (`ResourceLoader.LoadThreadedRequest`); it polls, takes
the result, instantiates and frees levels on the main thread only.

## How to test

`project/tests/Runtime/`: `QuantumRuntimeSuite.cs` (the autoload, task factory placement, `AsyncConfig.Global` with
the same factory, Quantum's and Realtime's log routing at every level, the dead-listener sweep, shutdown when it leaves
the tree, the quit token cancelled before that and renewed when it comes back), `RealtimeMainThreadSuite.cs` (a
Realtime connect over UDP, TCP and WSS to a closed loopback port: every `StateChanged` and `OnDisconnected` callback and
the `await` continuation on the main thread; offline), `QuantumRunnerSuite.cs` (local session with two delta time
types, the time source of all four at time scales 0.25 and 0, the cap after a 0.5 s frame, an undefined delta time
type, shutdown from a callback and right after the start, paused tree, freed starting scene, exceptions,
`RecordingFlags` recording without a manual start, replay with both asset sources) and `QuantumSessionStarterSuite.cs`
(`StarterScene.tscn` with two players starts a session with one `CallbackLocalPlayerAddConfirmed` per slot, its
configs and players, and a replay with input and checksums; a second starter logs once and starts nothing while a
runner runs; leaving the tree, also while starting; a missing `SimulationConfig` logged once, by Quantum; an exception
of the start logged once, by the starter; the session config values Unity derives; `--quantum-local-players` and
invalid arguments; the online start without settings or AppId, against a closed loopback port, and cancelled by leaving the tree; the codec properties through a
packed scene; the `QuantumSessionConfig` codec properties through a `.tres`; an embedded config and a shared `.tres`
(`StarterSceneSharedConfig.tscn`) start byte-identical session configs). The starter's `Map` is tested with a baked level in
`project/tests/Baking/StaticsBakerSuite.cs` (`Authoring/README.md`). The starter's reload, with its embedded session config, is part of the editor's hot-reload check
(`project/tests/Editor/HotReloadCheck.cs`). The sessions are built in code (`TestSession.cs`); `ThrowingSystem.cs` is
test code in the same folder and stays out of `QuantumUser/`. The asset database's wiring (a local session without a
resource manager, `QuantumRuntime` servicing and disposing `Global`) is in `project/tests/Assets/QuantumAssetDBSuite.cs`
(`Assets/README.md`). `QuantumMapLoaderSuite.cs` (editor code, `#if TOOLS`: the levels are baked at test time by
`tests/Views/BakedViewScenes.MapChangeSession`) covers the map loader: the first level and a verified map change loaded,
the old level freed and the views bound with no error on the way; a level the game added used and kept; a predicted map
change loading nothing until verified; a map without a level in the index and a level without its `QuantumMap` logged
once, by the loader only; the level freed when the game ends; a running load dropped when the loader leaves the tree.
The suite's process ends with Godot's `WARNING: 1 ObjectDB instance was leaked at exit`: a known Godot issue of threaded
loads, accepted ([`godot-dotnet-threaded-load-leak-at-exit.md`](../../../../docs/known-godot-issues/godot-dotnet-threaded-load-leak-at-exit.md)).
From the repository root:

```bash
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip>   # every step
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumRunnerSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite RealtimeMainThreadSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumSessionStarterSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumMapLoaderSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite GodotSpaceSuite
```

`GodotSpace`: `project/tests/Views/GodotSpaceSuite.cs` (3D one to one and `ModelFront`; 2D flip, scale, length, angle and
1000 round trips; the setting's default, a set value and two out-of-range values; the Euler round trip of 1000 random
rotations, R006 F2). The plugin's registration of the setting: `project/tests/Editor/QuantumEditorPluginSuite.cs`.
