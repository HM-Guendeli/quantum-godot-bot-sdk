# Replay (`Simulation/Replay/`)

Godot-free code of the determinism harness, compiled into the gameplay assembly (`Quantum` namespace), so the .NET
tests and the Godot harness use the same class. Design: `docs/architecture/session-runtime.md` (SR) "Determinism
harness" in the Quantum Godot repository (DEC-022, DEC-023).

| Class | Purpose |
|---|---|
| `ChecksumMatcher` | Compares the checksums a session computes with a recorded `ChecksumFile` and reports `Compared`, `Expected`, `FirstMismatchFrame` (with the recorded and computed values) and `Passed`. Quantum's own check, `QuantumGame.StartVerifyingChecksums`, only logs a mismatch. |
| `StartRecordingHandler` | Unity's `QuantumCallbackHandler_StartRecording`: `Subscribe(callbacks)` starts, on `CallbackGameStarted`, the input recording (on a resync from the next verified frame) and the checksum recording that the runner's `RecordingFlags` ask for. It finds the runner through `Game.Session.Runner` instead of Unity's registry, so one subscription serves every runner of a dispatcher. Godot's `QuantumRuntime` subscribes it to the global dispatcher; the .NET record test to its own. |

Quantum's replay and checksum tools are used as shipped (`GetRecordedReplay`, `QuantumReplayFile`, `ChecksumFile`);
only the comparison is ours. Replay and checksum files are read and written by `QuantumStandardJsonSerializer`
(`Simulation/Serialization/`).

```csharp
// After SessionRunner.Start of a Replay session, before its first Service():
using var matcher = new ChecksumMatcher(arguments.CallbackDispatcher, replay.Checksums);
// ... Service() until replay.LastTick is verified, or stop as soon as matcher.FirstMismatchFrame is set ...
if (matcher.Passed == false) {
  Log.Error(matcher.Describe());   // "6 of 72 recorded checksums compared, first mismatch in frame 70: recorded ..., computed ..."
}
```

A session that should record subscribes the handler before its game starts:

```csharp
var callbacks = new CallbackDispatcher();
// ... arguments.CallbackDispatcher = callbacks; arguments.RecordingFlags = RecordingFlags.Input | RecordingFlags.Checksums;
using var recording = StartRecordingHandler.Subscribe(callbacks);
var runner = SessionRunner.Start(arguments);
// ... Service() ..., then game.GetRecordedReplay(includeChecksums: true, includeDb: true)
```

## Invariants

- `Passed` needs at least one compared checksum and no mismatch: a replay without checksums, or one whose checksum
  frames the session never computes, fails.
- A computed checksum whose frame the file does not hold is not compared, so a recording that started later or ended
  earlier than the replayed range still verifies its own frames. Callers that need every recorded checksum compared
  check `Compared == Expected`, as the .NET verify test does.
- `FirstMismatchFrame` keeps the first mismatch; later checksums are still counted in `Compared`.
- A file that holds a frame twice is refused at construction (`ArgumentException`); a file read from disk is data,
  not trusted.
- Subscribe it to the dispatcher of the one session it verifies: it does not filter by game. In .NET each session
  gets its own `CallbackDispatcher`; Godot's global dispatcher runs one harness session at a time.
- `Dispose` unsubscribes; the results stay readable.
- `StartRecordingHandler` acts only on games whose session belongs to a `SessionRunner` (`Session.Runner`);
  checksums are recorded only when `DeterministicSessionConfig.ChecksumInterval` is above 0.

## Threading

Not thread-safe, and needs no lock: Quantum publishes `CallbackChecksumComputed` and `CallbackGameStarted` on the thread that calls
`SessionRunner.Service()` (the test thread in .NET, the Godot main thread in Godot), and the results are read there.
Checksums are computed for verified frames only, every `DeterministicSessionConfig.ChecksumInterval` ticks.

## The two hosts

Both hosts use the classes above with the test simulation (`project/QuantumUser/Simulation/TestSimulation/`), 600
recorded ticks, two players fed `TestSimulationInput.Scripted`, a checksum every 10 ticks, and share their recordings
through one folder that `tools/check.cs` names in `QUANTUM_REPLAY_DIR` (`.check/replays/`, cleared on every run).

| Direction | Records | Verifies | Assets when verifying |
|---|---|---|---|
| G→N | Godot harness, `godot-recording.json` | `ReplayVerifyTests.TheGodotRecordingVerifies` | the replay's copy |
| N→G | `ReplayRecordTests`, with the configs and asset copy of the Godot recording, `dotnet-recording.json` | Godot harness | the game's `.tres` files |
| G→G | Godot harness | Godot harness, another process | the game's `.tres` files |

- **Godot** (`project/tests/Replay/ReplayHarness.tscn`, `project/tests/README.md`): a headless scene with one mode
  argument. `--record=<file>` starts a local session through `QuantumSessionStarter` (`TestSimulationStarter.tscn`:
  `RecordingFlags.Input | RecordingFlags.Checksums`, `EngineDeltaTime`, the test simulation's configs in
  `tests/Replay/*.tres`) and writes `GetRecordedReplay(includeChecksums: true, includeDb: true)` after 600 verified
  ticks. `--verify=<file>` plays a replay with `InitForReplay` on the `.tres` database and `QuantumRunner.StartGame`,
  pumped by the runner node, with a `ChecksumMatcher` on the global dispatcher, and stops at the first mismatch. It
  prints one `[replay] PASS|FAIL` line and quits with 0 or 1.
- **.NET** (`project/Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests/Replay/`): `DotNetRunnerFactory`, synchronous
  `Start` and `Service(1.0)` in a loop, as Quantum's console runner. `StartRecordingHandler` on the test's own
  dispatcher starts the recording; the verify side uses the replay's asset copy (the tests have no `.tres` files).

Each recording must hold scripted input in at least half its ticks, counted on the verified frames: a slot's polled
input is used only from the update after its add is confirmed. That is around tick 181 in .NET (`Service(1.0)` runs
60 ticks per call) and around tick 64 in Godot (`--fixed-fps 60`, one tick per frame), so the first input-caused
checksum differs between the hosts; verifying replays the recorded input, so the verdict does not depend on it.

## How to test

The whole harness runs in `tools/check.cs` (`tools/README.md`, the determinism steps): Godot records, the tests
project (with `QUANTUM_REPLAY_DIR`) verifies that recording and writes its own, Godot verifies the .NET recording and
must fail with exit code 1 on the changed-input and changed-asset ones, and a second Godot process verifies the Godot
recording. The .NET side alone, without Godot:

```bash
dotnet run --project project/Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests -- --noresult --where "namespace == Quantum.Replay.Tests"
```

Without `QUANTUM_REPLAY_DIR`, or without `godot-recording.json` in it, the cases that need the Godot recording fail
and name the variable or the file; they are never skipped (the SDK suite does the same without `QUANTUM_PACKAGE`).

| Test | Shows |
|---|---|
| `ReplayRecordTests.RecordsWithTheGodotRecordingsAssets_AndWritesItAsJson` | N→G: a local session with the Godot recording's runtime config, session config and asset copy (`DotNetRunnerFactory`, synchronous `Start`, `Service(1.0)`, `RecordingFlags.Input \| RecordingFlags.Checksums` started by `StartRecordingHandler`, scripted input) records 600 ticks; `GetRecordedReplay(true, true)` is written as `dotnet-recording.json` and read back |
| `ReplayRecordTests.WritesARecordingWithAChangedInput_ThatFails` | `dotnet-recording-changed-input.json`: the checksums of the scripted input with the input of a recording whose input is shifted by one tick; it fails in .NET at the first mismatch, and the check requires the Godot verify to fail too |
| `ReplayRecordTests.WritesARecordingWithAChangedAsset_ThatFails` | `dotnet-recording-changed-asset.json`: recorded with doubled gravity, written with the unchanged asset copy; it fails in .NET, and in Godot against the unchanged `.tres` |
| `ReplayRecordTests.TheThreadedSystemRunsOnDotNetTaskRunnerWorkerThreads` | `SpinnerSystem` updates run on `DotNetTaskRunner`'s thread-pool threads (DEC-059); Quantum also runs slices on the thread that calls `Service()` |
| `ReplayVerifyTests.TheGodotRecordingVerifies` | G→N: the Godot recording plays in a Replay session on its asset copy: every recorded checksum is compared and matches |
| `ReplayVerifyTests.TheRecordedReplayVerifies` | A replay of the record path with configs made in code, read back from its JSON, verifies on its asset copy |
| `ReplayVerifyTests.AChangedInputFails_AtTheFirstMismatch` | The input of a recording with shifted scripted input fails, and the run stops at the first mismatch |
| `ReplayVerifyTests.AChangedAssetFails_AtTheFirstMismatch` | Doubled gravity in the replay's asset copy fails, and the run stops at the first mismatch |
| `ReplayVerifyTests.AReplayWithoutChecksumsFails` | Nothing compared is a failure |

The test simulation and its `FrameEmulator` tests are described in `project/QuantumUser/Simulation/TestSimulation/README.md`.
