# State inspector, editor side (`Editor/State/`)

The "Quantum State" bottom panel: the Runner, Globals, Systems and Entities of a running game, like Quantum's Unity
state inspector, with its debug commands (destroy entity, remove component, toggle system). The game side and the messages are in `Runtime/State/README.md`. Editor code, inside `#if TOOLS`,
namespace `Quantum.Editor`; `QuantumEditorPlugin` adds the panel and its debugger plugin and removes them.

| Type | Does |
|---|---|
| `QuantumStatePanel` | `[Tool] EditorDock`, bottom slot. Toolbar: instance, runner, Predicted/Verified, With and Without component menus, page buttons, frame line. A two-column `Tree` (name, value): Runner, Globals, Systems, Entities. `SessionReady`, `SessionEnded`, `Pull(send)`, `Receive(session, data)`, `SendCommand(item, send)`, `CommandOf(item)`. |
| `QuantumStateDebugger` | `[Tool] EditorDebuggerPlugin`: captures `quantum_state:*` of every session and hands `ready` and `frame` to the panel and `dump` to the "Quantum Frame Diff" panel (`Editor/FrameDiff/README.md`); `Send(session, data)` and `SendCommand(session, data)` (not while the session is inactive or at a breakpoint); `IsActive(session)`; `Inspect(session, instanceId)` selects a node in the Remote scene tree with Godot's `scene:inspect_objects`. |
| `QuantumStateReply` | Internal: one `frame` reply, read with every slot's type checked (null when malformed); `DumpOf(entity)`, `ViewOf(entity)`. |
| `QuantumStateDump` | Internal static: fills the items under a tree item from a dump text, in place. |

## How it pulls

Godot runs one debugger session per game instance it runs (several when the editor runs several instances). An instance is
listed once it sends `ready`; the first one is selected. A 0.1 s timer runs while the panel is visible and stops when
it is hidden. Each tick drops the instances whose session stopped and sends one pull to the selected instance, unless
a pull is in flight (given up after 1 s without answer) or the session is at a breakpoint. The pull is made from the
tree: the page, rows only while Entities is unfolded, the unfolded runner, globals and entities (at most 32), the
filters, and the component names until the panel has them. An answer from another instance than the selected one is
ignored.

## The tree

Runner and Globals start folded; unfolding one asks for its dump, which then shows as items (groups unfolded).
Entities start unfolded and show the page's rows: the entity (Quantum's `EntityRef` text, such as `E.00005.001`) and its components. A row starts
folded; unfolding it asks for its dump, one group per component. Folding drops the dump. Rows are reused by position:
a row that shows another entity than before (paging, filtering, entities created or destroyed) is folded again, so
the fold state never jumps to another entity. An unfolded entity whose reply names a view node gets a button (the `Node`
icon) next to its name; clicking it selects that node in the Remote scene tree and shows it in the Inspector. Folding
the row, or the row showing another entity, removes the button. Dump items are reused by position too and keep their fold state while
their name stays, so a refresh of an unchanged structure creates no item. When the list shrinks below the shown page,
the next pull asks for the last page.

## Commands and systems

Each entity row has a remove button (value column) that destroys the entity; each component group of an unfolded
entity has one that removes the component (its id is found from the group's name in the component names). Systems
starts folded; unfolded, it lists the game's systems in their hierarchy (the debug command system left out), each with
a checkbox that shows whether it is enabled itself, and "parent disabled" when it is enabled but a parent is not.
Clicking the checkbox sends a toggle; the next reply shows the result, as for every command: a command is never
answered. Commands go to the shown runner of the selected instance. A game without debug commands (no `DEBUG`) gets
disabled buttons and checkboxes whose tooltips say why, and the frame line adds "no commands: the game is not built
with DEBUG".

## Limits

No players, no dynamic assets, no entity creation from a prototype. The view link only goes from an entity to
its view node, not back: Godot has no public signal for a node selected in the Remote tree.
`scene:inspect_objects` is internal to Godot (it was `scene:inspect_object` before 4.5); `QuantumStateDebugger` names
the Godot version it was checked for, and a test fails on another version until the message is checked again. At most 32
unfolded entities per page get a dump. The panel's instances and fold state survive an editor assembly reload; the
game keeps running and its pulls go on.

## How to test

`project/tests/Editor/QuantumStatePanelSuite` (editor suite) feeds the panel replies in the protocol's slot order: the
plugin adds panel and debugger; pulls only for a ready instance, while visible and idle; the tree filled in place;
unfolded entities, runner and globals in the pull and their dumps as items; the remove buttons and their commands;
the Systems item in the pull, filled in place, and its checkbox's toggle command; disabled and stated commands for a
game without `DEBUG`; the view link on an unfolded entity with
a view and the `scene:inspect_objects` message and data, pinned to the Godot version; filters and paging in the pull; an ended
session dropped; the debugger's captures reach the panel. `Editor/HotReloadCheck` checks the panel and its debugger
after an assembly reload. A pull over the real debugger channel needs a game started by the editor, which the
headless check does not do.

```bash
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release> --suite QuantumStatePanelSuite
```
