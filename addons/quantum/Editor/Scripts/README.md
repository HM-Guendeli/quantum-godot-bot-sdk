# Quantum Script create menu (`Editor/Scripts/`)

The FileSystem dock's "Create New → Quantum Script" menu: Unity's "Create → Quantum" script items, which write a
source file from a template. Editor code, inside `#if TOOLS`, namespace `Quantum.Editor`, added and removed by
`QuantumEditorPlugin` next to "Create New → Quantum Asset" (`Editor/Assets/README.md`). Editor main thread.

| Type | Does |
|---|---|
| `QuantumScriptCreateMenu` | The `EditorContextMenuPlugin` in the `FilesystemCreate` slot. `BuildMenu(folder)`, `FolderError(folder, template)`, `NameError(folder, template, name)`, `PathOf(...)`, `CreateScript(folder, template, name, out error)`, `CreateNameDialog(folder, template)`. |
| `QuantumScriptTemplate` | One item: `Label`, `Description` (the tooltip), `DefaultName`, `Extension`, `IsSimulation`, `Text` with `#SCRIPTNAME#`, `Render(name)`. |
| `QuantumScriptTemplates` | `All`, the items in menu order. |

## Items

Unity's items (`QuantumEditorMenuCreateAssets`) and templates (`Editor/ScriptTemplates/*.cs.txt`), in this
repository's C# style. Every C# file is a class named after the file in namespace `Quantum`, as in Unity.

| Item | Default name | Writes | Goes |
|---|---|---|---|
| Qtn | `QuantumDefinition` | `.qtn` with a comment pointing at the DSL manual page (Unity: empty) | gameplay |
| System | `NewQuantumSystem` | `SystemMainThread` with `Update(Frame)` | gameplay |
| SystemFilter | `NewQuantumSystem` | `SystemMainThreadFilter<Name.Filter>` with a nested `Filter` struct | gameplay |
| SystemSignalsOnly | `NewQuantumSystem` | `SystemSignalsOnly` | gameplay |
| Command | `NewQuantumCommand` | `DeterministicCommand` with `Serialize(BitStream)` | gameplay |
| AssetScript | `NewQuantumAsset` | an `AssetObject` subclass | gameplay |
| InputScript | `NewQuantumInput` | a `Node` that answers `CallbackPollInput` (Unity: a `MonoBehaviour`) | Godot |
| EntityView | `NewQuantumEntityView` | a `QuantumEntityView` script with `OnActivate` and `OnUpdateView` (no Unity item) | Godot |
| EntityViewListener | `NewQuantumEntityViewListener` | a `Node, IEntityViewListener` (Unity: EntityViewComponent) | Godot |

Not offered: EntityViewComponent With Context and EntityViewContext (no view contexts, DEC-034), Scene (a level is a
Godot scene, made from the template level), UnityDB Scope (Unity's asset database), Asset... ("Create New → Quantum
Asset"). Godot's `script_templates` are not used either: they live in the game's own `res://script_templates/`, which
the addon does not own, and the script dialog matches them by Godot base class, which systems, commands and assets do
not have.

## Rules

- **Folder:** the gameplay project compiles only `QuantumUser/Simulation/**` and the codegen reads `.qtn` files under
  `QuantumUser/`; the game assembly leaves `QuantumUser/` out. So a gameplay item is enabled only in
  `res://QuantumUser/Simulation/` or a folder inside it other than `Generated/` (the code generator's), and a Godot
  item only outside `res://QuantumUser/`. A disabled item's tooltip says where it goes. Every created file therefore
  compiles where it is.
- **Name:** an ASCII C# identifier that starts with a letter (also a portable file name); not only lowercase letters
  (C# keywords, and warning CS8981 for other such type names); the file does not exist; for a C# file, no type of that
  name in `Quantum` (a duplicate), `Photon.Deterministic` or `Godot` (a class that hides it inside `namespace
  Quantum`), looked up in the game, gameplay, `Quantum.Engine`, `Quantum.Log` and GodotSharp assemblies the editor has loaded.
- **Create:** `CreateScript` writes the rendered template, UTF-8 without BOM, with `FileMode.CreateNew`, so an
  existing file is never written over, also one that appeared after the check; then `EditorFileSystem.UpdateFile`.
- **Dialog:** the item opens a `ConfirmationDialog` with the default name selected and a line that shows the file it
  writes or why the name is refused; OK is disabled while it is refused, Enter confirms. OK creates the file, selects it
  in the dock and opens a C# file in the script editor (or the external editor Godot is set to). A failed write is a
  Godot error naming the file. The dialog frees itself when it closes.

## Tests

- `tests/Editor/QuantumScriptCreateMenuSuite.cs` (editor suite): the items and their per-folder state, the name rules
  and refusals, an existing file that the create leaves unchanged, every template's filled-in name, the dialog's OK
  button and message line. It writes no file.
- The template game's check steps (`tools/README.md`, "The game template"): `tests/Template/TemplateScriptsCheck`
  creates every item in the scratch game through `CreateScript`, runs the code generator with the new `.qtn`, and the
  game must then build with no warning.

```text
dotnet run tools/check.cs -- --suite QuantumScriptCreateMenuSuite
dotnet run tools/check.cs -- --suite TemplateGame
```
