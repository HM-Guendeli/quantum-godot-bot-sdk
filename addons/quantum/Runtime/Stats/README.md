# Stats (`Runtime/Stats/`)

The basic stats panel of a Quantum session in Godot (DEC-038): an in-game overlay scene, the port of Unity's
`QuantumStats` and `QuantumMemoryStats` panels, and Quantum values as custom monitors in Godot's Debugger → Monitors
tab. Design: `docs/architecture/views-and-tools.md` (VT), "Stats overlay" and "Quantum monitors", in the Quantum Godot
repository.

| File | Does |
|---|---|
| `QuantumStats.tscn`, `QuantumStats.cs` | The overlay: a `CanvasLayer` (layer 100, `ProcessMode.Always`) with one `PanelContainer` holding a header line with a collapse button and two labels, row names and values. |
| `SmoothedValue.cs` (internal) | Unity's `SmoothedValue`: average, minimum and maximum of the last samples in a `Quantum.Core.RingBuffer<float>`. |
| `QuantumMonitors.cs` | The `Quantum/...` custom monitors of one runner, owned by its `QuantumRunnerNode`. |

## Usage

Instance `res://addons/quantum/Runtime/Stats/QuantumStats.tscn` in any scene ("Instantiate Child Scene"); the
template's levels have one. It shows the session of `QuantumRunner.Default`, works in release exports too, and needs no
setup. `Collapsed` (exported) starts it collapsed; the header button or `Toggle()` switches. The monitors need nothing:
run the game from the editor and open Debugger → Monitors, category `Quantum`.

## The overlay

Each frame `_Process` reads `QuantumRunner.Default` and, while a session runs, samples into one-second buffers
(`ceil(UpdateFPS × 1 s)` samples, as Unity): prediction (predicted minus verified frame number), verified frames per
update (the verified frame's advance since the previous frame), predicted frames per update (`Session.PredictedFrames`)
and simulation time (`Session.Stats.UpdateTime`). Every 100 ms (Unity's `UiRefreshIntervalSec`, real time from
`Time.GetTicksUsec`) it refreshes the labels and calls `Frames.Predicted.GetMemoryStats()` once.

| Row | Source |
|---|---|
| Verified frame, Predicted frame | `Session.FrameVerified.Number`, `Session.FramePredicted.Number` |
| Prediction | average, two decimals |
| Verified frames, Predicted frames | average (min-max) |
| Simulation time | average, in ms |
| Simulation | `Session.IsStalling`: `Stalling` or `Running` |
| Ping, Input offset | `Session.Stats.Ping` (ms), `Session.Stats.Offset` |
| Region | `NetworkClient.CurrentRegion` |
| Network in, Network out | bytes per second: the growth of `NetworkClient.RealtimePeer.Stats.BytesIn` / `BytesOut` over windows of at least one second (Unity's `UseCurrentBandwidth`); `-` until the first window ends |
| Entities, Entity memory | `GetMemoryStats().EntityCount`, `.EntityTotalMemory` |
| Heap memory, Heap pages, Pages free/full/used, Bytes allocated/reserved/committed | `GetMemoryStats().HeapStats` |
| Heap usage | `BytesAllocated / TotalMemory` in % |

The online rows show `n/a` unless the runner has a connected `QuantumRunner.NetworkClient` (the communicator's
client, Unity's property); a local session and a replay have none. Collapsed, the header shows
`Frame <verified>  Ping <ms> ms`, or `Frame <verified>  (local)`, with ` (stalling)` after the frame while the session
stalls. Without a running session the header says `Quantum: no session` and the values are hidden. When
`QuantumRunner.Default` changes, the buffers start again for the new runner.

Left out from Unity: the prefab lookup through `Resources`, the `EventSystem` bootstrap, the split into two scripts,
the editor menu item, the coloured rich text, and Unity's per-tick refresh of the two frame numbers (all rows refresh
at 10 Hz).

## The monitors

`QuantumRunnerNode` calls `QuantumMonitors.TryCreate(runner)` once, in the first frame its runner runs, and only when
`OS.IsDebugBuild()`; it calls `Sample()` after each `Service()`, and the runner's `OnShutdown` disposes them, which
removes the ids. Monitor ids are global, so `TryCreate` registers nothing and returns `null` while
`Quantum/Simulation Time` is registered: a second runner in the same process registers none while the first holds the
ids, and it does not take them over when the first shuts down; a runner that starts after that registers them.

| Monitor id | Type | Value |
|---|---|---|
| `Quantum/Simulation Time` | Time | average `Session.Stats.UpdateTime` since the last read (seconds; the tab shows ms) |
| `Quantum/Prediction` | Quantity | average `FramePredicted.Number − FrameVerified.Number` since the last read |
| `Quantum/Predicted Frames` | Quantity | sum of `Session.PredictedFrames` since the last read |
| `Quantum/Entities` | Quantity | `GetMemoryStats().EntityCount` of the predicted frame |
| `Quantum/Heap Allocated`, `Quantum/Heap Total` | Memory | `HeapStats.BytesAllocated`, `HeapStats.TotalMemory` |
| `Quantum/RTT` (online) | Quantity | `Session.Stats.Ping`, ms |
| `Quantum/Input Offset` (online) | Quantity | `Session.Stats.Offset` |
| `Quantum/Bytes In`, `Quantum/Bytes Out` (online) | Memory | bytes per second since the last read, from the peer's traffic totals |

The online ids are registered only when the runner has a `NetworkClient` when its game starts. A read of an averaged
value returns the average since the previous read (0 when nothing was sampled) and resets it. Godot reads custom
monitors once per second and only while a debugger is attached, so the averages cover that second; game code that
reads these ids itself splits the averages, so the ids are for the debugger only. The three heap and entity ids share
one `GetMemoryStats()` per process frame.

## Threading

Main thread only. The overlay runs in `_Process`; the monitors are created, sampled and disposed by the runner node and
runner on the main thread, and Godot's debugger reads them in its main loop tick: Godot's monitor map has no lock.

## Invariants

- Sampling allocates nothing: the overlay allocates only when `QuantumRunner.Default` changes and when it refreshes
  (one string per label), the monitors only when they are created.
- `GetMemoryStats()` walks every component set and the frame heap's pages; it runs at 10 Hz in the overlay and at most
  once per process frame in the monitors, never per sample. Measured (I028, Release): under 1 µs with 10k bodies and
  a small heap, about 11 µs with 10k bodies and 768 heap pages (VT open point 7).
- The monitors exist only in debug builds; the overlay has no debug-only gate.

## How to test

`project/tests/Stats/`: `QuantumStatsSuite` (the no-session state; the values of a local session after 120 ticks, the
online rows `n/a`; the collapsed line and expanding again; 1000 frames between two refreshes allocate 0 bytes,
expanded and collapsed) and `QuantumMonitorsSuite` (ids and types when the game starts, numeric values, a read resets
the average, no online ids in a local session, ids removed at shutdown; a second runner registers none, keeps none when
the first shuts down, and a third started after that registers them). The online rows and monitors are look-only steps
of the M3 walkthrough (T012). The cost of `GetMemoryStats()` is measured by
`project/Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests/Stats/GetMemoryStatsMeasurement.cs` (explicit, run alone on an
idle machine). From the repository root:

```bash
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumStatsSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumMonitorsSuite
dotnet run -c Release --project project/Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests -- --noresult --where "cat == Measurement"
```
