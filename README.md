# Quantum Bot SDK for Godot

A port of Photon's **Quantum Bot SDK 3.10.6** (HFSM, behaviour trees and utility theory) from Unity to Godot 4.8 (.NET) with
the Quantum Godot addon 3.1.1. AI documents are made in a visual editor or imported from Unity, compiled to Quantum assets and
debugged in the running game. What was ported and how is in `BOT_SDK_PORT_PLAN.md`.

| Folder | Content |
|---|---|
| `QuantumUser/Simulation/BotSDK/` | The Bot SDK's simulation, as Photon ships it. Changed lines have a `Quantum Godot:` comment. |
| `addons/quantum_bot_sdk/` | The Godot part: AI documents, their visual editor and compiler, the debugger, and the import of Unity's documents. |
| `Collectors/`, `QuantumUser/Simulation/Collectors/` | The Collectors sample: bots carry jewels to a box. |
| `Spellcaster/`, `QuantumUser/Simulation/Spellcaster/` | The Spellcaster sample: a spellcaster defends a castle with utility theory (UT). |
| `QuantumUser/Resources/DB/CircuitExport/` | The assets compiled from the documents. Do not edit them. |
| `tools/unity2godot/` | Converts what Unity's compiler made of the sample, which the tests compare our compiler with. |

## Build and play

1. Once per machine, from this folder, seed NuGet's package cache from the Godot download:
   `dotnet restore addons/quantum/Build/GodotPackages.csproj --source "<Godot folder>/GodotSharp/Tools/nupkgs"`
2. Open the folder in the Godot 4.8 .NET editor, build, and run the project (F5). Move with W, A, S, D or the arrow keys.
3. For the other sample, open `Spellcaster/Spellcaster.tscn` and run the scene (F6). Pick a skeleton and click on the field to send it.

## AI documents

An AI document is a `.tres` with a state machine, behaviour tree or utility theory graph. The sample's are in `Collectors/AI/` and
`Spellcaster/AI/`.

### Visual editor

Double-click a document in the FileSystem dock, or open the **Bot SDK** screen beside 2D, 3D and Script. **New...** makes a document.

- Right-click or press Space on the canvas to add a node. A link dropped on an empty place adds a node that fits.
- Double-click a node to open what is inside it, Escape to go back up. F2 renames, Delete deletes, Ctrl/Cmd+C, V and D copy.
- State machines: a state's last port starts a new transition. Drag the port of an existing transition to lead it elsewhere. Pull a link off an
  input to remove it.
- Behaviour trees run from top to bottom and from left to right: move a node sideways to change when it runs. The numbers show the
  order. Drag from the port below a node to a child, or to an empty place for a new one. Double-click a composite or leaf for its
  decorators and services. The right-click menu can mute a node with everything below it, and convert it to another class.
  A Shared Tree node runs the tree of another document.
- Utility theory: the agent runs the consideration with the best score, then the best one nested in it. The buttons on a consideration
  open its actions, rank, commitment and response curves; a double-click opens the curves. In a curve, double-click adds a key, dragging
  moves it, the grips of the selected key set its slope (with Shift only on one side), and the right-click menu has shapes and presets.
- Comments: **Comment** or the C key puts a frame with a text around the selected nodes; without a selection it adds a sticky note. A frame moves
  its nodes along. Drop a node on a frame to put it in; the node's right-click menu takes it out. Double-click a comment to change its text.
- **Find** or Ctrl/Cmd+F on the canvas lists the nodes of all graphs of the document. Search by name, class, node id or asset GUID.
- Undo and redo work as everywhere in Godot. The **History** dock lists the steps; click one to go back to it.
- The tree on the left has the states, tree nodes or considerations and the events, blackboard entries, constants and config values. Drag one onto the canvas
  to use it. Select it to edit it in the inspector.
- **Compile** saves and writes the Quantum assets. Click an error to go to its node.

### Values per bot

A document with config values compiles to a default `AIConfig`. For other values, create a Quantum asset of the type `Quantum.AIConfig`, pick the default as its
**Default Config** and press **Update Config**; the inspector then shows the values by name. Press it again when the document has got other config
values: it adds the new ones, removes the old ones and keeps yours. **Reset to Default** takes over all values. Give the asset to the
agent's `Config`.

### Watch a running bot

Run the game from the editor and go to the **Bot SDK** screen: **Running Agents** at the lower left lists the agents of all running
instances. Click one to open its document, which then shows what the agent does:

- State machines: the current state with the states around it, and the last three transitions, the latest in the strongest colour.
- Behaviour trees: yellow runs, green succeeded, red failed, violet was aborted. Decorators show their last check, services how much of
  their interval has passed. A tree that ends in each frame shows the results of its last run.
- Utility theory: the chosen considerations, with rank, score and cooldown above each one that was looked at. The line in a response curve is
  the current input, the number its score.
- The outline shows the values of the blackboard.

**View** selects the agent's view node in the Remote scene tree. To see game and graph at once, let the Bot SDK screen float in a window of its own.
The document can be edited meanwhile, but the game runs what was compiled before it started.

All HFSM, BT and UT agents are listed. `BotSDKDebuggerSystem.AddToDebugger(frame, entity, agent, "Team A/Guard")` gives one a name; slashes make
groups. An agent in a component of your own is listed when it is added this way.

The game's side is the autoload `BotSDKRuntime`, which the plugin registers. It only works with Godot's debugger connected and is empty in
release exports.

### Import and compile

- **Project > Tools > Bot SDK: Import Unity Document...** reads the `.xml` of a document in a Unity project (next to its `.asset`)
  into the folder that is open in the FileSystem dock, and compiles it. Import it from inside the Unity project: the GUIDs of
  the compiled assets and the assets that nodes refer to are looked up there.
- **Project > Tools > Bot SDK: Compile All Documents** writes the assets to the folder in the project setting
  `quantum_bot_sdk/compiler/output_folder` and removes those that a document no longer has.
- The order of the nodes in the file matters between transitions of the same priority: the first one wins. An import keeps Unity's.
- From a script: `godot --headless --editor --path . -- --bot-import=<file.xml> --bot-folder=res://<folder> --bot-compile`.
  The exit code is 1 after an error.

## Online and export

- Put your Quantum 3 AppId in the environment variable `QUANTUM_APP_ID`, not into a file of the repository. Then start several instances with
  `-- --quantum-online --quantum-room=<name>`.
- In an export preset, export **all resources**: Quantum finds its assets by GUID, which Godot does not see as a dependency.

Tests: `cd Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests && dotnet run`

Quantum and the Bot SDK belong to Exit Games; their terms apply to that code.
