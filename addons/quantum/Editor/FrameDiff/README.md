# Frame diff, editor side (`Editor/FrameDiff/`)

The "Quantum Frame Diff" bottom panel: after a checksum error in a game run from the editor, the frame dumps of every
client side by side with their differences, like Quantum's Unity Frame Differ window
(`QuantumEditorFrameDifferWindow`, `QuantumFrameDifferGUI`). The dumps come from the game over the state inspector's
debugger channel (`quantum_state:dump`, `Runtime/State/README.md`); `QuantumStateDebugger` (`Editor/State/`) hands
them to the panel. Editor code, inside `#if TOOLS`, namespace `Quantum.Editor`; `QuantumEditorPlugin` adds the panel
and removes it.

| Type | Does |
|---|---|
| `QuantumFrameDiffPanel` | `[Tool] EditorDock`, bottom slot. Toolbar: dump set (instance, runner, frame), reference client, previous and next difference, clear, summary. One column per client: a header (client, nickname, differing rows or "reference") and a read-only `TextEdit` with the aligned dump, invisible characters escaped. `Receive(session, data)`, `SelectSet`, `SelectReference`, `MoveToDifference`, `Clear`, `Escape`. |
| `QuantumFrameDiff` | Internal: aligns the dumps of one frame on a reference dump; `Line`, `Kind`, `Diffs`, `Differs`, `NextDifference`. |
| `QuantumFrameDiffKind` | Internal: same, modified, added, removed. |

## How Quantum delivers the dumps

On a checksum error the server sends the error to every client; each client sends its verified frame of that tick
(kept in the checksum snapshot buffer, online sessions only) and the server relays every client's dump to every
client. Each game therefore raises `CallbackChecksumErrorFrameDump` once per client, its own included, and one game
instance has every dump: nothing is merged across instances. The game's `QuantumFrameDumpSender` sends each as soon
as it comes; there is no pull.

## The panel

A dump set is the dumps of one frame of one runner of one instance (debugger session); a client's second dump of a set
is ignored, as Unity keeps the first. The first dump of a new set selects the set and reveals the panel
(`EditorDock.MakeVisible`), as Unity opens its window. Columns are ordered by actor id; the reference is the lowest
actor id until another is picked, and every other column is compared with it. Rows that differ have Unity's
backgrounds: orange for a modified line, green for a line only this client has, red for a row where only the reference
has a line. Empty rows keep the columns aligned, and scrolling one column scrolls the others. A refresh puts every
column's caret on the first differing row; "Previous difference" and "Next difference" move between them. "Clear"
drops every dump. The dumps live in Variant fields, so an editor assembly reload keeps them; each dump is kept as the
compressed bytes it came as, since a saved string would end at its first NUL, and the diff decompresses the shown set's
dumps when it is computed again on demand. Not ported from Unity: the search field, save and load to JSON, and the
in-game GUI of builds.

The dumps and nicknames come from other players, so the panel shows them with every invisible character escaped:
control characters but tab, format characters (bidi overrides, zero-width characters) and line or paragraph separators
as `\uXXXX`, a backslash as `\\`. Nothing is dropped or hidden: a C# string handed to a Godot control ends at its first
NUL (Godot defect, `docs/known-godot-issues/godot-dotnet-string-cut-at-nul.md`), and Quantum's dump of an empty `string`
field holds one (`_firstChar: \u0000`). The diff compares the dumps as they came; only the shown text is escaped.

## The diff

Unity's line diff without its GUI. Each other dump is compared with the reference dump line by line (ordinal): the
common first and last lines are cut off, the rest is matched with a longest common subsequence in slices of at most
2000 lines per side (Unity: 5000; a slice's table is at most 8 MB), and the unmatched lines between two matches are
paired as modified lines; extra reference lines are removed, extra lines of the dump are added before the next
reference line. The dumps are then merged into rows on the reference's lines, with empty rows where a dump adds lines
another lacks. Unity drops lines a dump adds after the reference's last line; this diff keeps them. A slice boundary can
split a shifted block, which then shows as a pair of equal lines (not marked) instead of one match. The diff runs on
the editor main thread when a set, its reference or its dumps change.

## Limits

Dumps reach the panel only from a game run with the editor's debugger (debug builds run from the editor, or with
`--remote-debug`). A dump larger than 4 MiB compressed is not sent (the game logs an error). Local sessions keep no
checksum snapshots and raise no checksum errors; the panel is for online games. The nickname travels as a Godot string
(the dump as compressed bytes), so a nickname with a NUL reaches the panel cut at it; it stays so, as a display name
(owner, 2026-12-17).

## How to test

`project/tests/Editor/QuantumFrameDiffPanelSuite` (editor suite) checks the alignment of modified, added, removed and
trailing lines, the reference switch and the sliced LCS, and feeds the plugin's panel dump messages in the protocol's
slot order: malformed and repeated dumps ignored, columns, headers and line backgrounds, moving between differences,
the scroll sync, dump sets and clearing, and a dump with a NUL and other invisible characters shown whole with them
escaped. `Editor/HotReloadCheck` checks that the panel keeps its dumps across an assembly reload, whole past a NUL.
The game side and a real checksum error are tested in `QuantumFrameDumpSenderSuite` and the online
`ChecksumErrorFrameDumpSuite` (`Runtime/State/README.md`).

```bash
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release> --suite QuantumFrameDiffPanelSuite
```
