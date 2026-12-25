# Online start (`Runtime/Online/`)

Starts a Quantum session online, the way Quantum's Unity integration does: matchmaking is Photon Realtime's public API
as shipped (`MatchmakingExtensions.ConnectToRoomAsync`, DEC-044), and this folder adds only what Unity's layer adds.
Design: `docs/architecture/session-runtime.md` (SR), "Online start and matchmaking", in the Quantum Godot repository.

| Class | Does |
|---|---|
| `QuantumNetworkCommunicator` | Quantum's `ICommunicator` over a `RealtimeClient`: the release's class (`QuantumUnityRuntime.cs:24600-24801`, stable 2333), see [Differences from the release](#differences-from-the-release). Sends Quantum's messages with `OpRaiseEvent` (reliable on channel 0, unreliable unsequenced on channel 1), receives them through `EventReceived`, services the client from `Session.Update`, and ends the connection when the runner shuts down as `ShutdownConnectionOptions` says (default `Disconnect`). |
| `QuantumServerSettings` | `[Tool, GlobalClass] Resource` (a tool script, so the starter's typed export receives it in the editor), Unity's `PhotonServerSettings`: the `AppSettings` values that apply to Quantum (AppId, version, name server, region, server, port, proxy, protocol, protocol fallback, auth mode, lobby statistics, network and client logging) and the room's `PlayerTtlInSeconds`, `EmptyRoomTtlInSeconds` and `EnableCrc`, with Unity's defaults. `CreateAppSettings()` returns a new `AppSettings` on each call. |
| `QuantumOnline` | `ConnectAndStartAsync`, the optional connect-and-start method (below), and `GetUserId`, the Photon `UserId` of a client id ([The client id](#the-client-id)). |
| `QuantumCommandLine` | The `--quantum-*` arguments of the dev online workflow, which `QuantumSessionStarter` reads ([Command line](#command-line)). |

`QuantumRunnerExtensions.InitForMultiplayer(runtimeConfig, sessionConfig, client, clientId, clientShutdownOption =
Disconnect, resourceManager = null)` (`Runtime/`) is Unity's `InitForMultiplayer`: `Init`, then
`GameMode = Multiplayer`, the client id and a new communicator, so by default the runner's shutdown disconnects the
client. Like `InitForLocal`, it takes the session config and an optional resource manager, which Unity's `Init` finds
by itself.

## Usage

```csharp
var arguments = new SessionRunner.Arguments {
  RuntimeConfig = runtimeConfig, SessionConfig = sessionConfig,   // required
  DeltaTimeType = SimulationUpdateTime.Default,                   // optional: anything Init does not set is kept
};
var runner = await QuantumOnline.ConnectAndStartAsync(serverSettings, arguments, players, roomName: null);
// Here State is already Running, as after StartGameAsync.
...
await runner.ShutdownAsync();   // waits for the disconnect
```

`ConnectAndStartAsync(serverSettings, arguments, players, roomName = null, clientId = null, client = null)` runs SR's
five steps:

1. builds `MatchmakingArguments`: `PluginName = "QuantumPlugin"`, `MaxPlayers = Input.MAX_COUNT`, the room name
   (`null` joins a random room or creates one), `GetUserId(clientId)` as `UserId` (client id default: a new GUID), the
   settings' TTLs, `EnableCrc` and `AsyncConfig.Global`, or, when `arguments.CancellationToken` can be cancelled, a
   copy of it whose token is linked to the caller's (as Unity's start UI links its token);
2. awaits `MatchmakingExtensions.ConnectToRoomAsync` with the caller's client or a new one;
3. opens a `ConnectionServiceScope`, which services the client until the session runs;
4. calls `InitForMultiplayer` with the arguments' configs and resource manager (`null`: `QuantumAssetDB.Global`) and
   awaits `QuantumRunner.StartGameAsync`;
5. calls `Game.AddPlayer(slot, players[slot])` for each local player, then closes the scope.

`InitForMultiplayer` replaces what `Init` sets (serializer, dispatchers, runner factory, task runner,
`PlayerCount = Input.MAX_COUNT`) and the game mode, client id and communicator; every other value of `arguments`
(`DeltaTimeType`, `RecordingFlags`, `StartGameTimeoutInSeconds`, `CancellationToken`, ...) is kept, as Unity's start UI
sets them after `InitForMultiplayer`. Missing configs, a null or too long player list, an empty client id and settings
without an AppId fail before anything connects.

On a failure, a timeout or a cancellation it closes the scope, shuts down a runner that has started (only possible when
`AddPlayer` throws; from the next continuation drain, as releases before 3.1.1 stable 2333 needed, which lost a
shutdown inside the start continuation:
`docs/upstream-reports/quantum-sessionrunner-shutdown-in-start-continuation.md`), awaits `DisconnectAsync` with an
uncancelled copy of `AsyncConfig.Global`, and rethrows the original exception: the caller sees one exception, and no
runner and no connection are left. A start that times out or is cancelled throws Quantum's `SessionRunnerException`
after Quantum shut the runner down (`SIM:9072-9094`); matchmaking throws Realtime's exceptions (`DisconnectException`,
`OperationCanceledException`, ...).

A Variant overload for GDScript, reporting through signals, comes in M5 (DEC-044, DEC-025).

## Command line

Testing online from the editor: "Debug > Customize Run Instances", "Enable Multiple Instances" on, a count, and
`--quantum-online` in the main run arguments; per-instance arguments only where an instance differs, such as
`--quantum-local-players=2` (R007 F4, DEC-046). Each instance's `QuantumSessionStarter` then starts online with its
`ServerSettings`.

| Argument | Effect | Default |
|---|---|---|
| `--quantum-online` | the starter starts online | local |
| `--quantum-room=<name>` | the room to join or create | debug builds: the debug room; release builds: `null`, a random room |
| `--quantum-client-id=<id>` | the client id, for reconnect tests (the Photon `UserId` is `GetUserId` of it) | a new GUID per process |
| `--quantum-local-players=<n>` | the first `n` of the starter's `Players`, in both modes | online the first, locally all |

`QuantumCommandLine.Current` parses `OS.GetCmdlineArgs()` and `OS.GetCmdlineUserArgs()` together, once per process,
so the arguments work with and without `--` (the editor passes them without it) and the default client id is one GUID
per process. `Parse(arguments)` reads a given array; only arguments that start with `--quantum-` are looked at. Each
of these throws an `ArgumentException` that names the argument, and `Current` throws it on every access: an unknown
`--quantum-` argument, a value on `--quantum-online`, a missing value on the others, an argument given twice, an empty
or blank room or client id, one over `MaxIdLength` (64) characters or with a control character, and a local player
count that is not plain digits in 1..`Input.MAX_COUNT`.

`GetRoomName()` is `--quantum-room`; else, in debug builds (`OS.IsDebugBuild()`), `DebugRoomName(OS.GetUniqueId(),
application/config/name)`: `quantum-dev-` and the first 8 bytes of the SHA-256 of `<machine id>\n<project name>`
(UTF-8) in lowercase hex. It is stable per machine and project, so one developer's instances meet, differs between
projects and between machines, so two developers on one AppId do not meet, and the machine id cannot be read back from
it. A debug build without a machine id throws and asks for `--quantum-room`. In release builds it is `null`.

## The client id

The client id is a secret between a client and the server: the slot of a player who dropped goes to whoever starts a
session with that client id, whatever its Photon actor (the manual's reconnecting page). Realtime's matchmaking creates
rooms with `PublishUserId = true`, so every client of a room reads every other client's Photon `UserId`; Quantum's Unity
start UI passes `Client.UserId` as the client id, which hands it to the room
(`docs/upstream-reports/quantum-clientid-published-as-userid.md`). `ConnectAndStartAsync` sets the `UserId` to
`GetUserId(clientId)` instead: `quantum-user-` and the first 16 bytes of the SHA-256 of the client id (UTF-8) in
lowercase hex. One client id gives one `UserId`, so a client that comes back with its client id (a reconnect test's
`--quantum-client-id`) rejoins as the same Photon user, and the client id cannot be read back from it as long as it
cannot be guessed (a new GUID cannot; an account name can). A game with its own matchmaking does the same.

## The AppId

A game's `QuantumServerSettings` holds its AppId (a Quantum 3 AppId: the room needs `QuantumPlugin`). When the
resource's `AppId` is empty or blank, `CreateAppSettings()` takes it from the `QUANTUM_APP_ID` environment variable
(DEC-045); with neither it throws an `InvalidOperationException` that names both. This repository keeps the resource's
AppId empty and sets the variable, which every instance the editor or a test launches inherits; never put it in
`override.cfg`. Our code never writes the AppId to a log line or a file; Realtime itself prints at most its first
eight characters (`AppSettings.ToStringFull`). Unity's best-region cache (`BestRegionSummaryKey`) is left out (SR open
point 7).

## Main thread

Everything here runs on Godot's main thread. `QuantumRuntime` sets `AsyncConfig.Global` to its main-thread task
factory before any Realtime call, so matchmaking, the service scope and `DisconnectAsync` run their callbacks and
continuations in Godot's continuation drain after `_Process`; during the game Quantum services the client through the
communicator inside `Service()` (SR "Realtime on the main thread"). There is no network thread of ours.

## Invariants

- The communicator is the release class with no logic change.
- `CreateAppSettings()` never returns a shared instance, never logs, and never succeeds without an AppId.
- The client id never reaches the room: the `UserId` `ConnectAndStartAsync` sends is `GetUserId` of it.
- After `ConnectAndStartAsync` throws, no runner it created is left under `QuantumRuntime` and the client is
  `Disconnected`.
- The code after `await ConnectAndStartAsync(...)` runs inside `Service()` with `State == Running`.

## Differences from the release

`QuantumNetworkCommunicator.cs` is the release's text, except:

- the obsolete `#region Legacy` (`ThisQuitBehaviour` and the `QuitBehaviour` enum, both replaced by
  `ShutdownConnectionOptions` in the release itself) is left out;
- the class summary says "uses Photon Realtime" instead of "uses Photon Realtime in Unity".

## Tests

- **Offline** (headless Godot, every check run): `project/tests/Runtime/QuantumCommandLineSuite.cs`: the arguments with
  and without `--`, the defaults, each invalid value, the local player count and the debug room rule.
  `project/tests/Runtime/QuantumSessionStarterSuite.cs` covers the starter's online mode against a closed loopback port.
  `project/tests/Runtime/QuantumOnlineSuite.cs`: the settings' AppId precedence and its error, with `QUANTUM_APP_ID`
  set and restored in-process with dummy GUIDs; the defaults against a new `AppSettings`; the matchmaking arguments;
  the `UserId` of a client id (stable, not containing it, a fixed known value); `InitForMultiplayer`'s arguments
  passing `Arguments.Validate()` with a client connecting to a closed port, and the communicator's shutdown
  disconnecting it; `ConnectAndStartAsync` against a closed UDP loopback port with no name server, failing and
  cancelled (one exception, no runner, client disconnected); invalid arguments rejected before connecting. Photon is
  never contacted.
  `dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <release zip> --suite QuantumOnlineSuite`
- **Online** (Photon cloud, `QUANTUM_APP_ID` set, never part of the normal check): `project/tests/Online/OnlineSmokeSuite.cs`,
  DEC-046's one-process, two-client smoke test in real time. Two clients enter a new room named by a fresh GUID through
  `ConnectAndStartAsync`, one player each (the second client uses the first one's region, so both meet); it passes
  when each game confirms its player once, both simulate 180 verified ticks with `ChecksumInterval` 60 and no
  `CallbackChecksumError`, every observed Realtime and Quantum callback runs on the main thread, and after
  `ShutdownAsync` both runners are shut down and both clients disconnected. It asserts counts and callbacks, never
  timings. `dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <release zip> --suite OnlineSmokeSuite`
  (or `--online` for every online suite). `CullingEffectSuite` reuses its session for DEC-046's culling-effect test
  (`Runtime/Culling/README.md`).
