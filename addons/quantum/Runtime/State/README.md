# State inspector, game side (`Runtime/State/`)

The game end of the editor's "Quantum State" panel (`Editor/State/README.md`), the port of Quantum's Unity state
inspector to a game that runs in another process. Data moves only over Godot's debugger channel (DEC-039): the editor
pulls, the game answers each pull once, and nothing is sent while the panel is hidden. Commands are Quantum's own
`DebugCommand`s, sent by the game on the editor's behalf; nothing new runs in the simulation. Design: R012 and
`docs/architecture/views-and-tools.md` (VT), "State inspector", in the Quantum Godot repository. The same capture
carries the frame dumps of a checksum error to the editor's "Quantum Frame Diff" panel (`Editor/FrameDiff/README.md`):
the one message the game pushes without a pull.

| Type | Does |
|---|---|
| `QuantumStateProtocol` | Internal static: the capture name `quantum_state`, the messages `ready`, `pull`, `frame` and `cmd`, the slot order of each, the command kinds, the system flags, and the limits (100 rows per page, at most 200 per reply, at most 32 dumped entities). Shared by both sides. |
| `QuantumStateRequest` | Internal. One pull: runner index, predicted or verified frame, the "with" and "without" component sets, page start and size, the unfolded entities, runner and globals unfolded, component names wanted. `ToArray()` (editor), `Read(data)` (game: checks every slot's type, cuts every value to its bounds, drops unregistered component ids). |
| `QuantumStateCommand` | Internal. One command: runner index, kind, entity, component id, system runtime index. `ToArray()` (editor), `Read(data)` (game: every slot an int, kind known), `TryCreatePayload(frame)`: checks the command against the frame and makes the payload with Quantum's own `DebugCommand` factories. |
| `QuantumStateReplyBuilder` | Internal. Builds one `frame` reply for the running runners under `QuantumRuntime`; a dumped entity's view node comes from the `EntityViewManager`s that observe the shown runner's game (group `EntityViewManager.Group`); the systems while unfolded. `FindRunning` gives the runner indices of pulls and commands. |
| `QuantumFrameDumpSender` | Internal. `QuantumRuntime` registers it in `_EnterTree` when `EngineDebugger.IsActive()` and unregisters it in `_ExitTree`. While registered it subscribes `CallbackChecksumErrorFrameDump` and sends each dump as one `dump` message; a dump larger than `MaxDumpBytes` compressed is not sent and logged as an error. |
| `QuantumStateResponder` | Internal. `QuantumRuntime` creates it in `_EnterTree` when `EngineDebugger.IsActive()`; `Register()` adds the capture and sends `ready`, `Unregister()` (`_ExitTree`) removes the capture. A `pull` is answered by one `frame`; a malformed one by nothing. A `cmd` is sent with `DebugCommand.Send` when it applies and the build has debug commands; it is not answered. |

## Messages

| Message | Direction | Data |
|---|---|---|
| `quantum_state:ready` | game → editor, once per run | empty: this instance answers pulls; the editor pulls no instance that has not said so |
| `quantum_state:pull` | editor → game | runner index (int), verified (bool), with and without (`PackedInt32Array` of component ids), page start, page size (ints), unfolded entities (`PackedInt32Array` of index, version pairs), runner unfolded, globals unfolded, component names wanted, systems unfolded (bools) |
| `quantum_state:frame` | game → editor, once per pull | runner ids (`PackedStringArray`), shown runner index (-1: none), frame number (-1: none), verified, live entity count, matching entity count, page start, rows (`PackedInt32Array`: index, version, component count, component ids, per entity), dumped entities (`PackedInt32Array` of pairs), their dumps (`PackedStringArray`), their view nodes' instance ids (`PackedInt64Array`, 0: no view), runner dump, globals dump, component names by id (empty unless asked), debug commands work (bool: `DebugCommand.IsEnabled`), systems (`PackedInt32Array`: runtime index, depth, flags per system, depth first; flag 1 enabled itself, 2 enabled with its parents; empty while folded), their type names (`PackedStringArray`) |
| `quantum_state:dump` | game → editor, pushed, once per received dump | runner id (string, empty when no runner runs the game), frame number, actor id (ints), the actor's Photon nickname (string, empty when unknown), the dump (`PackedByteArray`: the UTF-8 text of `CallbackChecksumErrorFrameDump.FrameDump`, compressed with Quantum's `Compression.CompressString`) |
| `quantum_state:cmd` | editor → game, not answered | runner index, kind (0 destroy entity, 1 remove component, 2 toggle system), entity index, entity version, component id, system runtime index (ints) |

A dump is Quantum's `FramePrinter` text, as Unity's inspector shows it: `name: value` lines, `name:` for a group, two
spaces of indent per level. An entity's dump has one group per component, named after its type
(`FramePrinter.AddPointer`, Unity's `DumpPointer`); the globals' dump is `frame.Global` as `_globals_`; the runner's
dump is written here: id, state, delta time type, recording flags, communicator (online), the session's mode, frames,
stalling, pause, time scale, input offset, predicted frames, elapsed time and stats (Unity's runner fields without its
JSON dumps of the configs).

## Performance

One pass over the entity pool per pull (`TryGetEntityByIndex` up to `EntityCapacity`) with one `ComponentSet` test per
entity; component ids are listed only for the rows of the page. The row buffer, the runner list and the printer are
reused: a pull without dumps allocates about 1.6 KB of managed memory (the reply's `Array` and its packed arrays),
the same with 200 or 5200 entities, and takes about 0.2 ms over 5200 entities (`QuantumStateReplySuite`, `[state]`
lines). Dumps use reflection and cost what Unity's per-frame dumps cost, but only for unfolded items, at most 32
entities, at most ten times a second. `FramePrinter` allocates a 10 M-character `StringBuilder` (Quantum's choice), so
the printer is created on the first dump only. Reading a component through `Unsafe.GetPointer` marks its table block
as written, as Unity's inspector does; that flag only makes the next frame copy copy the block.

## Security

The capture exists only under a debugger (`EngineDebugger.IsActive()`: a debug build run from the editor or with
`--remote-debug`); release exports and runs without a debugger have none. Every value of a pull is type-checked and
bounded before use: page size ≤ 200, unfolded entities ≤ 32, component ids within the registered ones, entity
references checked with `Frame.Exists`. A command is checked against the runner's predicted frame before it becomes a
`DebugCommand`: the entity is alive, the component is registered and on the entity, the system index is in range and
is not the debug command system (disabling it would stop every later command, so it is neither listed nor toggled).
Commands only exist where Quantum's do: `DEBUG` defined and `QUANTUM_DEBUG_COMMAND_DISABLED` not (`DebugCommand.IsEnabled`),
which Godot.NET.Sdk defines for the Debug and ExportDebug configurations; a release build ignores them, and the panel
disables its controls. These checks guard the editor's own game only: in such a build Quantum's debug command system
runs the `DebugCommand`s of every client in the room, whatever they hold, which is Quantum's design (Unity's
development builds alike) and why the guide asks for release exports (`docs/guide/online.md`, Security).

## Threads

The capture runs on the main thread in Godot's debugger poll, between frames, never inside `Service()`. The editor
sends no pull while the game is stopped at a breakpoint.

## View link

For each dumped entity the reply carries the instance id of its view node (`EntityViewManager.GetView`), found in the
managers of the group `EntityViewManager.Group` whose game is the shown runner's; the group is read only when the pull
has unfolded entities. The editor sends the id back in Godot's own `scene:inspect_objects` message, which Godot's
`SceneDebugger` in the game handles: it selects the node in the editor's Remote scene tree. An instance id names a node
of the game the editor runs, nothing more; the game receives no message of ours for it.

## Frame dumps

After a checksum error every client sends its verified frame of that tick and the server relays every dump to every
client, so each game raises `CallbackChecksumErrorFrameDump` once per client, its own included. The sender reads
`FrameDump` inside the callback (Quantum decodes the frame into a checksum snapshot frame and restores it after the
callback; Unity's handler reads it there too) and sends it compressed: Godot's debugger peer drops a message larger
than its 8 MiB buffer, and `MaxDumpBytes` (4 MiB compressed) keeps a dump well below it. The text's content follows
the game's `SimulationConfig.ChecksumErrorDumpOptions`; a session without checksum snapshots (local, or
`ChecksumSnapshotHistoryLengthSeconds` 0) gets Quantum's raw frame data instead. Nothing is sent without a checksum
error, and the subscription costs nothing per frame.

## Commands

As Unity's inspector: destroy an entity (`DebugCommand.CreateDestroyPayload`), remove a component
(`CreateRemoveComponentPayload`), enable or disable a system (`CreateToggleSystemPayload` with its runtime index),
each sent with `DebugCommand.Send`, which adds it as a command of local player slot 0. The game's `DebugCommand`
system runs it in the simulation, deterministically and online too. A command needs a local player: a game that only
spectates (no player added) sends none, so the reply reports commands off for it and the responder refuses them. Materializing a prototype (`CreateMaterializePayload`) is not offered: it needs
an `EntityPrototype` asset picked in the editor and serialized for the game.

## How to test

`project/tests/State/QuantumStateReplySuite` (headless game suite, local session): the pull's encoding and bounds, the
filter, paging and counts, the dumps, the view node of a dumped entity, names only when asked, systems only when
unfolded, the responder's single answer, commands that destroy an entity, remove a component and toggle a system in
the running session and the ones refused, and the allocation per pull. The debugger transport itself is Godot's and is not driven by the check.

```bash
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release> --suite QuantumStateReplySuite
```

`project/tests/State/QuantumFrameDumpSenderSuite` (headless game suite, local session) hands the game two clients'
dumps with `QuantumGame.OnChecksumErrorFrameDump`, as the online session does: one message per dump in slot order, the
compressed text, the editor's diff finding the changed frame, the size limit and no message after `Unregister`. The
online suite `project/tests/Online/ChecksumErrorFrameDumpSuite` forces a real checksum error between two clients (one
changes the RNG session of its verified frame) and checks that both games send both clients' readable dumps of the
same frame and that the diff shows the change.

```bash
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release> --suite QuantumFrameDumpSenderSuite
QUANTUM_APP_ID=<AppId> dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release> --suite ChecksumErrorFrameDumpSuite
```
