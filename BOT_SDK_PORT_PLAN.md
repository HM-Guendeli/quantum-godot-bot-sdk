# Plan: porting Quantum Bot SDK (3.10.6) to Quantum Godot

Source: `~/Downloads/Photon-Quantum-Bot-Sdk-3.10.6.unitypackage`.
Target: this project (Godot 4.8 .NET) with the Quantum Godot addon 3.1.1-preview.
Sample: `~/Downloads/Quantum-BotSdk-Sample-Development-3.0.5` (Quantum 3.0, Bot SDK 3.9.3).
Editor spec: the Bot SDK manual that ships in the addon, `addons/quantum/Sdk/docs/addons/bot-sdk/*.md`, plus the decompiled editor DLL.

## What's in the package

| Part | Size | Port |
|---|---|---|
| `Simulation/` (HFSM, BT, UT, blackboard, AIConfig, AIParam, debug events, 5 `.qtn`) | ~8.6k lines of C# | copy, unchanged |
| `Assemblies/quantum.botsdk.editor.dll` (visual editor, compiler, debugger windows) | ~340 types, **compiled, no source**, Unity IMGUI | **write new** on Godot's `GraphEdit` |
| `Editor/Scripts` (AIConfig editor, 3 property drawers) | ~500 lines, about 40% commented out | small inspector plugin |
| `View/` (`BotSDKDebugger`, 5 generated `QPrototype*`) | ~25 lines | one node |

So the effort is almost entirely in part 2. The package has no sample game; the separate sample has:

- **3 AI documents with their compiled assets**, one per model: `CollectorHFSM`, `CollectorBT`, `SpellcasterUT`.
- ~1.5k lines of simulation and ~300 lines of view code (Collectors, Spellcaster).

## What was already tested

In a throwaway copy of this project (nothing here was changed apart from adding this file):

- The simulation has no `#if` and no `UnityEngine` reference. Unedited, it generates code and compiles with **0 errors**.
- One headless test ran an HFSM, a BT and a UT agent together for 60 frames: passed, as did the 31 existing tests.
- All 52 concrete Bot SDK asset types were checked against the addon's asset codec. Everything can be stored in `.tres`,
  including `AIParam*`, `FPAnimationCurve` and `List<KeyValuePair>`, **except `EntityRef`** (see 1).
- The sample's simulation, written for Quantum 3.0, needs only **3 lines** changed to compile: two `TriggerDecorators` calls in
  `SearchCollector.cs` miss `ref aiContext`, and one `UTManager.Update(frame, default, …)` in `CollectorsAISystem.cs` is ambiguous.
  It was compiled, not run.
- Not tested: anything in the editor, saving through real `.tres` files, exports, online.

**Found in M1:** a fourth line-up change was needed in the sample. `CollectorSampleHelpers.SetupAsBot` initialized an HFSM agent
before the entity had the component, which Bot SDK 3.10 rejects; it runs when a player disconnects or bots fill the room.
A fifth one fixes a bug of the sample: it only listened to trigger enter, so a collector that already touched the box or a jewel
could stand still forever (6 of 80 test games, and always the HFSM bot in the level, whose seed is fixed).
Unity's compiled HFSM and BT assets load from `.tres` and play as designed (33 tests pass, 9 of them on those files).

---

## 1. Simulation: verbatim

1. Install the addon: copy `addons/quantum`, add its `<Import>` to the `.csproj`, remove the Android `TargetFramework` line,
   build twice, enable the plugin.
2. Copy `Simulation/**` to `QuantumUser/Simulation/BotSDK/`, without `.meta` and `.asmref`.
3. Add `CS1572;CS1573` to `NoWarn` in the game-owned `Quantum.Simulation.Dotnet.csproj.include`: Bot SDK's XML comments
   produce these warnings.
4. Add `BotSDKSystem`, `BotSDKTimerSystem` (needed by BT services and `WaitLeaf`) and `BotSDKDebuggerSystem` to the test
   level's `SystemsConfig`.
5. Turn the throwaway test into proper NUnit tests per AI model: transitions, events, hierarchy, reactive decorators,
   dynamic composites, services, momentum, cooldown, blackboard initial values, component removal.

**The one problem: `EntityRef`.** `AIConfig.Value.EntityRef` and `AIBlackboardInitialValue.AsEntityRef` cannot be stored, and
the codec prints a red error for each, once per run. The value is meaningless in an asset. **Decided:** both fields get
`[NonSerialized]`, two lines with a `Quantum Godot:` comment. These are the only edits to the addon's simulation.

---

## 2. Editor: the visual editor, written new

### Approach
- The DLL cannot run in Godot (`UnityEditor`, IMGUI). Decompiled, it is ~53k lines, but the compiler is only ~2k, and that is the
  part whose behaviour must match exactly.
- Use the decompiled code as a **reference for behaviour**, and write our own code. Nothing decompiled goes into this repo.
- Everything lives in `addons/quantum_bot_sdk/`, separate from `addons/quantum`, which stays unedited.

```
addons/quantum_bot_sdk/
  Runtime/            BotSDKDebugger node, debug sender (game process)
  Editor/Documents/   document model, save/load
  Editor/Compiler/    document -> Quantum assets, free of Godot types
  Editor/Graph/       GraphEdit canvas, nodes per AI model, search popup
  Editor/Panels/      hierarchy, events, blackboard, constants, config
  Editor/Debugger/    agent list, highlighting
  Editor/Inspector/   AIConfig, blackboard entries
```

### Documents
- One Godot resource per AI document (HFSM, BT or UT), opened by double click. It is editor-only, so exports leave it out.
- Each action, decision, leaf, etc. holds a **real instance of its Quantum class**. Its fields come from the addon's
  `AssetPropertyCodec`, so user classes appear by themselves and the addon's FP and asset-reference editors can be reused.
- Node types are found by reflection, using Bot SDK's own attributes (`BotSDKHidden`, `Category`, `Tooltip`, `Required`).
- A class that was renamed or deleted keeps its data and shows as a "missing type" node.

### Compiler
Kept free of Godot types so NUnit can test "document → assets → run in `FrameEmulator`" without an editor. The rules, checked
against the decompiled compiler:

| Model | What must be baked |
|---|---|
| All | arrays are never null (the simulation relies on it); `CircuitId` = node id; muted nodes and links are dropped; `BotSDKRequired` slots give errors |
| HFSM | the default state is swapped to index 0 of `StatesLinks` / `ChildrenLinks`; a muted or missing default state is an error |
| HFSM | `Level` = depth, at most 8 (`Timers[8]`); `Index` counts over the **whole document**, so state history only works with up to 8 states (a Unity limit too: warn) |
| HFSM | events are sorted by name, `EventKey` = position + 1; transitions by priority, highest first; ANY transitions come before normal ones of equal priority |
| HFSM | ANY transitions are copied into each state of the level, honouring its include/exclude list; portals become plain transitions to their target |
| BT | only nodes reachable from the root; children ordered by **x position**; `Id`: root 0, then composites, then leaves, each followed by its decorators |
| BT | decorators form a chain above their node; `TopmostDecorator` only when `IsDynamic`; services have their own id counter; `BTDataIndex` slots are numbered over the tree |
| BT | `SharedBT` is inlined per use, with `CircuitId` = `<node>/<shared node>` |
| UT | `Depth` starts at **1**, not 0; roots are the unlinked considerations; `CooldownCancelsMomentum` defaults to true |
| Values | constants are inlined with source `Value`; blackboard, config and function nodes set `AIParam.Source`, `Key`, `FunctionRef` |

**Reference check.** Compile the three imported sample documents and compare every field with Unity's output, matching nodes by
`CircuitId`. The sample does not use ANY transitions, portals, transition sets or `SharedBT`, so those get hand-written tests.

- Output: `QuantumUser/Resources/DB/CircuitExport/{HFSM,BT,UT,Blackboard,AIConfig}_Assets/`, one `.tres` per asset: the document's
  main asset as `<name>.tres`, its nodes in a folder `<name>/`. The folder is a project setting.
- GUIDs are a hash of document id, node id and role. Recompiling or renaming keeps every reference, and all machines get the
  same result. Unity's own GUID function depends on Unity asset ids and cannot be reproduced.
- Recompiling removes assets whose nodes are gone, and only files this document created.
- Curves: edited on the node, baked to `FPAnimationCurve` with 33 samples (resolution 32), as Unity's
  compiler does. Godot's `Curve` has no weighted tangents: imported keys that use them keep Unity's baked samples until edited.

### Importing Unity documents
- A menu entry reads the `.xml` of a Unity AI document (nodes, slots, links, variables, positions, zoom) and writes our document.
- If the compiled `.asset` is there too, its GUIDs are taken over by `CircuitId`, so existing references keep working.
- Asset references in slots use Unity's file GUIDs and are resolved through the `.meta` files of the Unity project.

### Graph view
Godot 4.8's `GraphEdit` covers zoom, minimap, snapping, copy/paste signals, comment frames (`GraphFrame`), dropping a link on
empty space to create a node, and finding the connection under the mouse (for transitions).

- **HFSM**: states with one port per transition; double click opens the state or transition sub-graph, with a breadcrumb;
  ANY, portal and transition set nodes; default state; mute; priority; collapse.
- **BT**: root, composites, leaves; decorators and services listed on the node and edited in its sub-graph; execution
  numbers; "Convert to…"; shared BT.
- **UT**: considerations with sub-graphs for actions, rank, commitment and response curves; nested considerations.
- **Shared**: fuzzy node search, left panels with drag and drop, sticky notes, undo through `EditorUndoRedoManager`,
  compile this / compile all, errors that jump to the node.

**Main unknown (solved in M4):** `GraphNode` ports are on the left and right only, while Bot SDK draws behaviour trees top-down. A top-down
view needs overrides of the port drawing, hit zones and connection lines. Try this first in M4; the fallback is a
left-to-right tree with order from top to bottom, where import swaps the x and y positions.

### Debugger
In Unity the editor and the game share a process, so the DLL just subscribes to `BotSDKEditorEvents`. In Godot the game is a
separate process, so it needs a bridge, modelled on the addon's State Inspector:

- **Game side:** subscribes to `BotSDKEditorEvents` and `BotSDKDebuggerSystemCallbacks`, and sends batched messages over
  `EngineDebugger`, only for the agent selected in the editor. Not present in release exports.
- **Editor side:** an `EditorDebuggerPlugin` with the agent list (custom labels with `/` as hierarchy), then highlighting:
  current states and last transitions; BT success, failure, running and aborted; UT scores, ranks and cooldowns;
  live blackboard values.

### Inspectors
- `AIConfig`: only the value matching each entry's type, plus "Update Config" and "Reset to Default".
- `AIBlackboard` entries on one line. The blackboard initializer editor is commented out in Unity too: skip it.

---

## 3. Client

| Unity | Godot |
|---|---|
| `BotSDKDebugger : QuantumEntityViewComponent, IBotDebug` | `BotSDKDebugger : Node, IEntityViewListener, IBotDebug` in the view scene; keeps the `EntityRef` from `OnActivate` |
| Selecting the GameObject selects the agent | Godot has no signal for a selection in the Remote tree. The agent list is the main way; it links to the view node, as the State Inspector does |
| 5 `QPrototype*` wrappers | not needed: components are picked in `QuantumEntityPrototype`. To confirm with a baked prototype in M1 |

### Test level: the Collectors sample
Port the Collectors simulation (its actions and leaves are what the documents refer to) with a simple Godot level: collectors
looking for jewels and bringing them to a box, some run by the HFSM and some by the BT. The Spellcaster's simulation comes too,
for the UT document, with plain shapes and no effects.

## Milestones

Each ends with something to try in the editor.

| | Content | Done when |
|---|---|---|
| **M1** | Addon, simulation with the two edits, tests, `BotSDKDebugger`; Collectors simulation and simple level, with Unity's compiled HFSM and BT assets converted to `.tres` | collectors play in Godot with Unity's own compiled AI |
| **M2** | Document model, Unity document import, compiler for all three models, no UI | our compiled output matches Unity's for the 3 documents |
| **M3** | Graph editor with HFSM, panels, constants/config/blackboard/function nodes, undo | `CollectorHFSM` opens, is changed, compiled and played |
| **M4** | BT: top-down trial first, then the full editor | same with `CollectorBT` |
| **M5** | UT, response curves, simple Spellcaster level | same with `SpellcasterUT` |
| **M6** | Debugger bridge and highlighting | selecting a running bot lights up its graph |
| **M7** | Inspectors, comments, node finder, history, README, cleanup, export and online check | released build and two clients run the bots with equal checksums |

M1 can reuse the asset part of the converter from the Skills port (`git archive dbcc04d tools/unity2godot`).

HFSM comes first because its sub-graphs, slots and panels are reused by the other two.

### Status

**M2 is done**: the three imported documents compile to Unity's 88 assets with no difference in any field, curve samples included.
What it showed:

- Unity's compiler goes through nodes in the order of its internal tree, not by id. It decides between transitions of equal
  priority, so our documents have an order of their own, and the import takes over Unity's.
- Our documents are simpler than Unity's: no root, container or variable data nodes, and a transition is one node.
- Muted actions leave no empty entry in the action list, and muted behaviour tree links are left out. Unity does neither.
- Not done: weighted curve tangents give a warning on import instead of keeping Unity's samples, and nothing warns that
  state history works with at most 8 states.
- A node whose class is missing keeps its values in our documents, but not during the import from Unity.

**M3 is done**: `CollectorHFSM` can be opened, changed, compiled and played. What it showed:

- Values are edited on the nodes with Godot's own property editors, so the addon's FP and asset pickers work there too.
- Undo stores the whole document before and after a change, as Godot types. That survives an assembly reload, and so do unsaved
  changes.
- The screen is an `EditorDock`, new in Godot 4.8, and can be a window of its own.
- Documents have an order (see M2), but the editor does not show or change it: at equal priority the older transition wins.

**M4 is done**: the same with `CollectorBT`, drawn from top to bottom as in Unity. What it showed:

- The top-down view needed no fallback. Godot 4.8 lets a script draw ports, decide where they are grabbed and shape the lines. A
  tree port keeps the place Godot calculates at the side, and is drawn and grabbed at the top or bottom.
- Decorators and services start at one node in the inner graph, where Unity has two.
- Muting a node mutes the link to its parent, as in Unity. Single decorators and services cannot be muted, in Unity neither.
- "Convert to..." works for every node with a class. Links and values that do not fit the new class are dropped.

**M5 is done**: `SpellcasterUT` can be opened, changed, compiled and played in `Spellcaster/Spellcaster.tscn`. What it showed:

- Response curves have an editor of our own instead of Godot's `Curve`: that one has no steps, which the sample uses, and it keeps an
  undo history apart from the document's.
- The compiler refuses a curve that ends at an input of 0: the simulation divides by it.
- Two marked edits in the Spellcaster simulation. Quantum 3.1.1 logs an error for `GetPlayerCommand` without an index, and the sample
  initialised its agent twice, which lost the first one's lists in the frame heap.
- Still not done: weighted curve tangents give a warning on import instead of keeping Unity's samples.

**M6 is done**: picking a running agent in the Bot SDK screen opens its document and lights it up. What it showed:

- The editor asks about ten times a second and the game answers once, as the State Inspector does. The game only records the picked agent.
- The states of tree nodes, the current state and the cooldowns are read from the verified frame, so an agent can be picked at any time. Only what
  the frame does not hold comes from the debug events: last transitions, aborts, checks, ranks, scores and curve inputs.
- Events of predicted frames are dropped, so a rollback cannot show something that did not happen. Tried in M7 with two clients.
- Differs from Unity: a tree that ends in each frame keeps showing its last results, where Unity shows nothing, and considerations that a
  decision did not look at show no old numbers.
- Not ported: Unity's debug points, which pause the game when an agent reaches a node.

**M7 is done**: an exported release build and two clients run the bots of both samples with equal checksums. What it showed:

- Checked on one Mac over Photon's cloud, with random input from both players: 2078 verified frames of the Collectors and 2228 of the Spellcaster were
  equal, while about 2000 frames per client had been predicted wrongly and were simulated again.
- Comments are Godot's `GraphFrame`. Its title has one line, so the text is drawn above the frame.
- There is no history panel of our own: Godot's History dock lists the steps of the documents.
- A transition's line behind a node took the clicks on that node.
- Not checked: different platforms or computers in one room, and exports for Windows and Linux.

## Risks

1. **Reference data is one version line older** (3.9.3 against 3.10.6). A difference may come from a changed compiler, so each one is
   checked against the decompiled 3.10.6 code before it counts as our bug.
2. **Editor size.** This is much larger than the Skills editor tools. M3 decides whether the approach holds.
3. **Assembly reloads** while a document is open: unsaved changes must survive. Test with a window, not headless.
4. **Licence of the sample.** Shipping Photon's runtime code is settled (you checked the terms). The sample is different: its
   `License.txt` allows using the *code* in your application "without any Assets", and limits models, textures and effects to internal
   development. So the public repo gets no art from the sample. Kenney's and KayKit's packs can be downloaded from their own sites
   under CC0; Sherbb's particles are an Asset Store package and stay out.

## Decisions made

1. `EntityRef`: the two `[NonSerialized]` lines.
2. The sample is the reference data for the compiler, and its Collectors game the test level.
3. Unity documents are imported, starting with the sample's three.
4. The DLL may be decompiled, as a reference only.
5. Photon's runtime code may be in the public repo.
