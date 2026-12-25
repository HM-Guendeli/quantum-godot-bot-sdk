# Asset editor tools (`Editor/Assets/`)

The editor side of the asset database: the asset index builder, which writes the Assets section of
`res://QuantumUser/QuantumAssetIndex.tres` (`QuantumAssetIndex`, `Runtime/Assets/`) so the loader, the inspector
editors and the view registry find assets without loading them (DEC-051); the inspector editors for FP, GUID and asset
reference fields; the FileSystem dock's "Create New → Quantum Asset" menu; and the "Quantum Assets" bottom panel. Design:
`docs/architecture/assets-and-baking.md` (AB), "The asset index", "Editing: FP, AssetRef and GUID fields" and "Editor
tools for assets", in the Quantum Godot repository. Editor code, inside `#if TOOLS`, namespace `Quantum.Editor`.

| Type | Does |
|---|---|
| `QuantumAssetIndexBuilder` | `ListTresFiles(directory)`: every `.tres` file the editor's file system lists. `Rebuild(root, files)`: loads the index under `root`, rebuilds its Assets section, keeps the other three, writes the file only when the Assets section changed. `BuildAssets(root, files, index, errors)`: the scan alone, into an index in memory. `QuantumPath(path, root)`. `IndexFile`, `BakedFolder` (relative to the root). |
| `QuantumAssetIndexBuildResult` | `Success`, `Errors` (one line each, starting with the file it is about and `": "`, naming any other file in the message), `AssetCount`, `Written`, `Elapsed`. |
| `QuantumAssetIndexReader` | An editor tool's own instance of an index file: `Refresh()` reads the file's bytes and loads it again (`CacheMode.Ignore`, the old instance disposed) only when they changed; `Index`; `ProjectIndexPath`. |
| `QuantumInspectorPlugin` | Gives `INT` properties with the hint strings `quantum_fp`, `quantum_guid` and `quantum_asset_ref:<Type>` the three editors below ([Inspector editors](#inspector-editors)), also each element of a packed array with such an element hint, and the type of each component of a `QuantumComponentList` the component type picker. |
| `FpProperty` | FP as decimal text. `Format(raw)`, `TryParse(text, out raw)`. |
| `GuidProperty` | A GUID, read-only, and "New". |
| `AssetRefProperty` | A picker over the index entries of the field's type, assets and baked views; takes dropped assets, view scenes and entity prototype scenes. `Choices(index, type)`, `Describe(index, type, guid)`, `TryGetDroppedGuid`, `SceneRefusal`. |
| `ComponentTypeProperty` | The type of a component in a `QuantumComponentList`, picked by component name from a list with a filter field ([Component type picker](#component-type-picker)). `Describe(prototype)`, `Choices(filter, taken, current)`. |
| `QuantumAssetCreateMenu` | "Create New → Quantum Asset → type" ([Create menu](#create-menu)). `AssetTypes()`, `BuildMenu(folder)`, `CreateAsset(folder, type)`. |
| `QuantumAssetPanel` | The "Quantum Assets" bottom panel ([Asset panel](#asset-panel)). `Refresh(errors)`, `RefreshIfIndexChanged()`, `ClickTarget`, `GuidText`, `PathText`, `SplitError`. |

`QuantumEditorPlugin` runs the builder on `res://`:

- when the plugin loads, through a one-second debounce timer, and after every `EditorFileSystem.filesystem_changed`
  (a burst of changes gives one rebuild); while the file system scans, or the plugin's rescan after a bake or codegen
  run is pending (`Editor/Baking/README.md`, "Triggers"), the rebuild waits for the scan's own change signal, so it
  never sees the empty tree of a starting editor; when the index file is missing, a change signal outside a scan
  rebuilds at once instead; when the FileSystem dock moved a recorded scene since, the timer bakes it instead, which
  rebuilds the index too;
- after every bake (`Editor/Baking/README.md`), including the one of the stale scenes in `_Build()` before play,
  after the codegen; an index error returns `false` and cancels play; and the one before every export
  (`QuantumExportPlugin`, I022, DEC-111), where an index error is an error of the export;
- from "Project → Tools → Quantum → Rebuild Asset Index" and the asset panel's "Rebuild Index", which always print a
  summary.

Errors go to the editor's output with `GD.PushError`, followed by a summary line; a summary is also printed when the
file was written. The baker reports its rebuild with its own errors and summary. The plugin's two reporters
(`RebuildAssetIndex` for `res://`, `BakeProjectScenes`) also list the errors in the asset panel. The export plugin then
adds the index and every file it lists to the export (`Editor/Baking/README.md`, "Export").

**A game without an index** (a fresh install): the plugin writes it the first time it loads, at the change signal
that ends the editor's first scan. It does not wait for the debounce, because an import-only run
(`--headless --editor --import`, as in CI) quits right after that signal; such a run creates the index too. That
index has the Assets section only; views come from bakes, which only saved and recorded scenes get, so the game
template, which has view scenes, levels and entity prototype scenes, ships its index with them baked and its bake outputs in
`QuantumUser/Baked/` (`Templates/Game/Template/README.md`). The index is
committed with the game, so the headless runner and an export, which run no plugin, find it.

## The scan

A file is an asset when its first line starts with `[gd_resource ` and names `script_class="QuantumAsset"`. The builder
then reads lines up to the `[resource]` section and takes its first `AssetType = "..."` and `Guid = ...` lines; Godot
writes them right after the `script` line, and the builder stops there. It follows quoted strings across lines, so the
text of a multi-line string (a `resource_name`, a kept value) and the lines of a `[sub_resource]` never count; outside a
string, `;` starts a comment to the end of the line, as in Godot's parser. The builder does not parse every form
Godot accepts (a key written twice, where Godot keeps the last; leading spaces; quoted keys): a hand-crafted file can
make its entry differ from what loads, so the loader checks the loaded asset's GUID against its entry (AB "Loading").
Embedded assets have no file and are never indexed; other `.tres` files, scenes and binary `.res` files are not
assets.

Entries are sorted by file path. An authored asset's Quantum path is its path without the root and the extension
(DEC-050): `res://QuantumUser/Resources/Foo.tres` is `QuantumUser/Resources/Foo`. A file under
`QuantumUser/Baked/` is a bake output: its Quantum path is the path of the scene whose record lists its GUID, without
`res://` and extension, plus `|` and the type name, for example `levels/Level1|Map` (DEC-060).

Errors, each leaving its file out of the index:

| Error | Message (after the file) |
|---|---|
| no `AssetType` line | `the asset has no AssetType; it is not indexed.` |
| a type name the type table does not resolve to a concrete `AssetObject` (unknown, abstract, not an asset, not a plain quoted name) | `AssetType <text> is not a concrete Quantum asset type; ...` |
| GUID zero, missing, not a number, or with a reserved type bit (`AssetGuid.ReservedBits`, R005 F1) | `invalid GUID <text> (zero, or a reserved type bit set); ...` |
| the GUID of an earlier file in path order; that one stays indexed | `duplicate GUID <guid>, also in <first file>; ...` |
| a file in `Baked/` that no scene record claims | `a bake output that no scene record claims; bake its scene or delete the file.` |
| an index file that does not load or whose arrays do not line up (a bad merge) | written again with empty baker sections; "Bake all scenes" fills them |

## Invariants of the index builder

- **Nothing is loaded.** Asset files are read as plain text (.NET `StreamReader`), never through `ResourceLoader`, so
  a file cannot run code or print load errors during a scan. Type names resolve only through
  `AssetPropertyCodec.TypeTable` (`QuantumTypeTable`), never `Type.GetType`. Text from a file appears in an error
  only cut to 120 characters.
- **The builder owns the Assets section only.** Views, Map entity views and Scenes are the baker's and are kept as
  loaded.
- **Unchanged means untouched.** The file is written only when the Assets section differs from the loaded one (or the
  file is missing or unreadable), so it keeps its bytes and write time and the write causes no rebuild loop. Godot
  keeps the file's ids across writes, so a change and its undo give the same bytes.
- **Each reader owns its index instance.** The builder, the baker, `AssetRefProperty` and the asset panel load the
  file with `CacheMode.Ignore`: the builder disposes its instance at the end of `Rebuild`; the picker (one
  `QuantumAssetIndexReader` for all pickers) and the panel (its own) hold one and dispose it when the file's bytes
  change. No index is in Godot's resource cache and none is left to the finalizer. A cached resource whose C#
  wrapper the GC collected crashes the editor when it is loaded again before the finalizer ran (Godot defect,
  `docs/known-godot-issues/godot-dotnet-collected-wrapper-reload-crash.md`); the suites cover it with `FinalizerGate`
  (`RebuildsLeaveNoIndexToTheFinalizer`, `PickerReadsLeaveNoIndexToTheFinalizer`). A load of 1000 assets takes about
  8 ms (`index load` in `ScansAThousandAssetFiles`' `[index-scan]` line), hence the picker's byte comparison.

## Inspector editors

Godot's default inspector edits every asset field except three kinds, which `AssetPropertyCodec` marks with hint
strings on `INT` properties (DEC-049). `QuantumInspectorPlugin` gives them small `EditorProperty` editors on every
object, so a plain `[Export(PropertyHint.None, "quantum_fp")] long` on a node or resource gets the same editor as a
codec property. Every other property keeps Godot's editor.

| Hint | Editor | Shows | Stores |
|---|---|---|---|
| `quantum_fp` | `FpProperty` | the raw value as decimal text | the raw value nearest to the typed decimal |
| `quantum_guid` | `GuidProperty` | Quantum's GUID text (`AssetGuid.ToString(false)`, hexadecimal), read-only; the number as stored in the file as tooltip | `AssetGuid.NewGuid()` on "New" |
| `quantum_asset_ref:<Type>` | `AssetRefProperty` | the Quantum path of the referenced asset or the scene path of the referenced view, "None", "Missing (<GUID>)" or "<path> (not a <Type>)", the last two in the editor's error colour | the GUID of the picked index entry, 0 for "None" |

- **FP text.** `Format(raw)` writes the shortest decimal (invariant culture, at most five fraction digits, no trailing
  zeros) that converts back to the same raw value: the nearest five-digit decimal is at most 5·10⁻⁶ away, less than half a raw unit (2⁻¹⁷ ≈ 7.6·10⁻⁶). `TryParse` takes an
  optional sign, digits and an optional point with fraction digits (up to 64 characters, surrounding white space
  allowed) and rounds the exact decimal to the nearest raw value, halves away from zero, with integer arithmetic: never
  through a `double`, which has no fraction bits left above 2³⁷ (R005 F4). Anything else, an exponent, a comma or a
  value outside the int64 raw range is refused, and the field shows the stored value again. Text is committed on Enter
  and when the field loses the focus.
- **"New"** is how a developer fixes a duplicate GUID reported by the index or the baker; there is no other "New GUID"
  action.
- **The picker** opens a menu built when it is pressed: "None" and every index entry whose type is the field's type or
  derives from it (`AssetRef` without a type: every entry), by path, the current one checked. The field's type
  name is compared with the base types of `QuantumTypeTable`'s types, never resolved by `Type.GetType`.
- **Views** (X017): the index's Views section lists the baked views, `EntityView` assets without a file, by GUID and
  scene path. The picker treats each as an entry of type `Quantum.EntityView` named by its scene path
  (`res://characters/Character.tscn`), as Unity names a view by its prefab: an `AssetRef<EntityView>` field (and an
  untyped `AssetRef`) lists them, shows a set view by its scene path, and a view GUID in a field of another type shows
  as "<scene> (not a <Type>)". A GUID is looked up in the Assets section first, then in the Views section.
- **Drag and drop**, as on Unity's `AssetRef` field: one `.tres` dragged from the FileSystem dock onto the picker's
  button (Godot's file drag data, `{ "type": "files", "files": [path] }`) is taken when the index lists the file as an
  asset of the field's type or a derived one, and one scene (`.tscn` or `.scn`, as the baker) when the field takes
  views and the index lists a view for that scene; the button forwards the drop (`SetDragForwarding`), and
  `TryGetDroppedGuid` looks the GUID up in the index. A scene dropped on a field that takes views but that the index
  does not list as a view (not a view scene, or not baked yet) is taken only to say why: `Drop` shows `SceneRefusal`'s
  message as an editor toast (warning) and changes nothing.
- **Entity prototype scene drop** (I021), as Unity takes a dragged prefab: one scene dropped on a field that takes
  `EntityPrototype` (`AssetRef<EntityPrototype>`, an untyped `AssetRef`) gives the scene's baked entity prototype: the
  index's record of the scene (Scenes section) lists its output GUIDs, and the one the Assets section lists as a
  `Quantum.EntityPrototype` is stored. A scene without one (not an entity prototype scene, not baked yet) is refused
  with a toast (`NotAnEntityPrototypeMessage`). A field that takes both views and entity prototypes (an untyped
  `AssetRef`) takes a scene that gives one of them; a scene that is both a view and an entity prototype scene (an
  entity prototype scene with its own view) is refused with a toast naming both entries
  (`ViewAndEntityPrototypeMessage`), so the developer picks one from the menu; a scene that is neither gets
  `NeitherViewNorEntityPrototypeMessage`. Fields of other types (a `Map` field and a level scene included) refuse scenes
  silently, as before. Nothing is loaded. Anything else (another type, a file the index does not
  list, several files, another kind of drag, a read-only field) is refused and Godot shows the "no drop" cursor. A
  drop is stored like a pick from the menu. `GuidProperty` takes no drops: an asset's own GUID must stay unique.
- **Arrays.** A packed array of FP, GUID or asset reference values (`FP[]`, `List<FP>`, `AssetGuid[]`, `AssetRef[]`,
  `AssetRef<T>[]`) stays one `PackedInt64Array` (DEC-080), with Godot's per-element hint: `TYPE_STRING` and
  `2/0:<hint string>` (an `INT` element, no hint, the hint string of the table). Godot's array editor
  (`EditorPropertyArray`) creates each element's editor with `EditorInspector.instantiate_property_editor`, which asks
  the inspector plugins first, with no object and the element's hint; `_CanHandle` takes any object, so each element
  gets the editor of a single field, bound to the array editor's element (`indices/<i>`). An element's `EmitChanged`
  goes to the array editor, which writes the whole array through the inspector: one undo step. Add, remove, reorder
  and paging are Godot's. A plain `[Export(PropertyHint.TypeString, "2/0:quantum_fp")] long[]` gets the same, and so
  do a dictionary's packed `Name/keys` and `Name/values` (a `Dictionary<AssetGuid, AssetRef<T>>` gets GUID keys and
  pickers as values).

Invariants: the picker reads only the index: it compares the file's bytes on each update and loads it again, past
Godot's resource cache, only when they changed (`QuantumAssetIndexReader`), so it is always current; it never loads an
asset or scene file. An index whose
arrays do not line up (`IsConsistent`, a bad merge) counts as no index until the builder writes it again. The editors
change values only through `EmitChanged`, so the inspector records an undo step. Their child controls' signals are C#
events: they are freed with the editor and never disconnected (DEC-082 does not apply).

## Component type picker

A `QuantumComponentList` stores each element's type in `Components/<i>/__type` as the prototype's full name
(`Quantum.Prototypes.PlayerLinkPrototype`), with an enum hint of those names. `QuantumInspectorPlugin` gives that
property, on a component list only, a `ComponentTypeProperty` instead of Godot's dropdown, as Unity names components in its list:

- The button shows the component name as the DSL writes it (`PlayerLink`; `QuantumComponentList.ComponentName`, the
  type of the prototype's `[Prototype]` attribute), the prototype as tooltip; "None" for an element without a type; a
  value that names no component prototype (a kept value, `Runtime/Authoring/README.md`) as it is, in the error colour.
- Pressing it opens a `PopupPanel` with a filter `LineEdit` and an `ItemList` of `QuantumComponentList.ComponentTypes`
  (no implicit or node physics type), in name order, without the types the list's other elements hold; the element's
  own type is selected. Typing keeps the names that contain the text, ignoring case.
- A left click on an entry, or Enter in the filter for the first entry, stores the entry's prototype full name through
  the inspector (one undo step) and closes the list. Removing an element is the array editor's remove button.

Nothing in the files changes: the stored values and the hint are the same as with Godot's dropdown.

## Create menu

`QuantumAssetCreateMenu` is an `EditorContextMenuPlugin` in the FileSystem dock's "Create New" slot
(`ContextMenuSlot.FilesystemCreate`), which hands it the selected folder. Godot frees the submenu on every popup, so
`_PopupMenu` builds a new "Quantum Asset" menu each time.

- **Types:** the concrete `AssetObject` types of `QuantumTypeTable` (`Quantum.Engine`, the SDK simulation and the game)
  without `EntityView` (a view comes only from a baked scene, DEC-036) and without `[Obsolete]` types, as Unity.
- **Grouping:** Unity's `QuantumEditorMenuCreateAssets.GroupByBaseTypes`. The types are grouped by their base type
  right below `AssetObject`, ordered by name; a group that is one type without subtypes is an item, any other group a
  submenu, grouped the same way below its type. So an abstract base with subtypes is a submenu, and a concrete type
  with subtypes is a submenu that lists the type itself and its subtypes. Labels are type names without namespace; the
  tooltip is the full name.
- **Create:** `CreateAsset(folder, type)` saves `QuantumAsset.Create(type)` (a new GUID, Quantum's defaults:
  `Runtime/Assets/README.md`) as `<folder>/<TypeName>.tres`, or `<TypeName>2.tres`, `3`, ... when the file exists, so
  it never overwrites; it tells the editor's file system (`UpdateFile`) and rebuilds the game's asset index at once, so
  the new asset can be picked right away. The menu entry then selects the file in the dock and opens it in the
  inspector. A failed save is a Godot error naming the file.

Godot's New Resource dialog shows the one `QuantumAsset` entry; its `AssetType` dropdown picks the type (DEC-048) and
gives the new object the same defaults.

## Asset panel

`QuantumAssetPanel` is an `EditorDock` in the bottom slot (`DockSlot.Bottom`, title "Quantum Assets"; 4.7's dock API,
which replaces `AddControlToBottomPanel`), added by the plugin in `_EnterTree` (`AddDock`) and removed and freed in
`_ExitTree`. It replaces Unity's Quantum asset DB window without its load, unload, sources, scopes, GUID overrides and
JSON export (R005 F6).

- **Rows.** A `Tree` with the columns GUID (`AssetGuid.ToString(false)`, hexadecimal), type (short name; the full name
  as tooltip), Quantum path and file. The GUID column is as wide as its widest GUID: it does not clip its content and
  its cells do not trim their text, so the tree measures the GUIDs with its theme's font, font size and margins, which
  the editor theme scales with the editor scale (no fixed pixel width); the other columns share the rest, 1:2:2. First
  the errors of the last index rebuild or bake the plugin ran, in the editor's error colour: the whole error, its file
  first, in one cell expanded across the row, whose other cells stay empty so that nothing is drawn over it, the whole
  error as tooltip. Then the Assets section in index order (authored assets and bake outputs, `scene|Type`), then the
  Views section: type `EntityView`, no Quantum path (a view has none), the scene as file. An error's file is the text
  before its first `": "`: every builder and baker error starts with its path, and the editor allows no `:` in file
  names.
- **Search.** A case-insensitive substring of the GUID text, the type's full name, the Quantum path or the file (an
  error's text) keeps a row; an empty or blank search keeps all. The label beside it counts the rows.
- **Click.** Selecting a row selects its file in the FileSystem dock (`EditorInterface.SelectFile`); an asset row also
  opens it in the inspector (`EditResource`), which loads the file: the only load the panel makes. A view row selects
  only its scene, an error row only its file, and a file the editor's file system does not list is not selected.
- **Actions.** "Copy GUID" (assets and views) and "Copy Path" (assets) put the selected row's text on the system
  clipboard; "Rebuild Index" runs the menu's "Rebuild Asset Index".
- **Refresh.** The plugin's reporters call `Refresh(errors)` after every rebuild of the game's index and every bake;
  it reads the index again if its bytes changed and refills. The plugin's `filesystem_changed` handler and the panel's
  own visibility change call `RefreshIfIndexChanged()`, which refills only when the bytes changed (an index pulled
  from version control). The search refills from the held index.
- **Only the index is read** to fill and filter, through the panel's own `QuantumAssetIndexReader`; asset and scene
  files are never loaded for it.

The plugin's reporters are static, so the plugin keeps the panel in a static field as well; an assembly reload resets
statics, and the plugin sets it again in `OnAfterDeserialize`. Godot runs a script's constructor again on a reload
while the node and its children stay, so the panel builds its controls in `_Ready`, which runs once, and its fields
(the controls, the errors) are restored by the reload; its index reader is disposed in `OnBeforeSerialize` and
created again at the next refresh. Its controls' signals are C# events to its own methods: freed with them, never
disconnected (DEC-082 does not apply). Filling 1000 entries takes about 20 ms and the tree's next layout about 70 ms:
the tree shapes every cell's text for the row heights, and the GUID column's width only reads the GUID cells' sizes
that layout measured (well under 1 ms, cached by the tree until the rows change). Filtering them takes 1–35 ms
(`[asset-panel]` line of `QuantumAssetPanelSuite`).

## Hot reload

The plugin connects the file system's `filesystem_changed` and `sources_changed` and its timer's `timeout` by method
name (`new Callable(this, MethodName...)`), not through C# events. Such a connection is resolved by name, so it stays
equal across an editor assembly reload and `_ExitTree` disconnects it. A C# event connection to `EditorFileSystem`
survives the reload and is still delivered, but the restored callable's hash changes, so `-=` in `_ExitTree` fails with
"Attempt to disconnect a nonexistent connection" and the connection is left behind (a Godot defect,
`docs/known-godot-issues/godot-dotnet-delegate-disconnect-after-reload.md`). The menu's
`IdPressed` stays a C# event: it is never disconnected (Godot frees the submenu) and the hot-reload check presses it
after the reload. The hot-reload check also runs a file system scan after the reload and checks that it schedules an
index rebuild, that the reloaded inspector plugin still gives plain exports with the Quantum hints their editors, and
that the asset panel has one table, filters and is refreshed by a rebuild.
The inspector and create menu plugins are `RefCounted` objects the plugin adds in `_EnterTree` and removes in
`_ExitTree`; Godot reloads their scripts with the assembly.

## Threads

Editor main thread: the plugin's timer, menu and `_Build()`, the inspector editors, the create menu, and the tests. A
rebuild blocks the editor for its length.

## Performance

Measured by I007 (exclusive machine, the owner's Godot 4.7.1 GUI editor open and idle; headless Godot 4.7.2 editor,
`Debug` build, Windows 11, .NET 10): 1000 `SimulationConfig` assets (94 properties each) saved by Godot, five scans
per process in nine processes (eight alone, one inside a full check). `BuildAssets` over the 1000 files: 36–52 ms
warm, 77–109 ms for the first scan of a process (JIT and the first file opens). Reading only the first line of each
file: 33–54 ms, so the `AssetType` and `Guid` lines add about 5 ms per 1000 files. (R005 E4 measured 125–129 ms for
the first lines of 1008 files with its spike's reader; its setup is not repeated here.)

## How to test

```bash
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip>
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumAssetIndexBuilderSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumInspectorSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumAssetCreateMenuSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumAssetPanelSuite
```

`project/tests/Editor/QuantumAssetIndexBuilderSuite` (headless editor): the project's files as the editor lists them
(`tests/Editor/IndexFixtures/`: an asset, a plain resource and a resource that embeds an asset; only the first is
indexed, and the committed index holds the same entries); Quantum paths of authored and baked files; baker sections
kept; duplicate, invalid, unknown-type and orphan errors with their messages; decoy lines in sub-resources, multi-line
strings and later lines; an unchanged rebuild keeps bytes and write time, a change and its undo give the same bytes;
an inconsistent index is written again; `_Build()` returns `false` with an invalid asset in the project (an error is
announced to the check); a file system change starts the debounce and the rebuild runs; 1000 saved assets are scanned
(timings printed as `[index-scan]`), and an asset with many fields saved by Godot has `AssetType` and `Guid` right
after the `script` line. The other cases work in `user://tests/asset-index/` as a project root (`IndexTestProject`).
The menu entry is checked by `QuantumEditorPluginSuite`.

`project/tests/Editor/QuantumInspectorSuite` (headless editor): `FpProperty.Format` and `TryParse` round-trip R005's
FP stress set (the special values and 22 000 random raw values over the whole range) in the shortest and in the exact
decimal form, with known texts, large values above 2³⁷ and refused texts; a real `EditorInspector` gives plain exports
(`tests/Editor/InspectorProbe`) and a `QuantumAsset`'s codec properties the three editors and leaves a plain integer
to Godot; typing into the FP field stores the raw value, typing back the shown text keeps it, invalid text keeps it;
"New" stores a valid GUID each time, also into a `QuantumAsset`'s object; `AssetRefProperty.Choices` over an index in
memory (exact types, an abstract base, a concrete base with a subtype, untyped, unknown names); on the project's index
the picker shows the path, lists "None" and only matching entries, stores the picked GUID, shows an unlisted GUID as
missing, takes a dropped file of the right type and refuses another, and loads no asset file
(`ResourceLoader.HasCached`); views (X017) in memory: `Choices` lists them by scene path for `EntityView` and untyped
fields only, `Describe` shows a view, a view in a field of another type and missing GUIDs, a dropped baked view scene
gives its GUID, and an unlisted `.tscn`/`.scn` on a view field gets `SceneRefusal`'s message while other fields and
several files get none; on the project's index with one view entry appended for the case (`ViewFieldsPickAndTakeBakedViews`,
the file's bytes restored in `finally`, as `PickerFollowsIndexFileChanges` does), an `AssetRef<EntityView>` field and
array element show, list, pick and take the view scene, an unbaked scene changes nothing, a material field shows the
view as not a material and refuses scenes; in Godot's array editor (opened through its size button), the elements of packed FP,
GUID and reference arrays, plain exports, codec arrays and lists and a dictionary's keys and values, get the three
editors and an enum array Godot's enum editor; typing, picking, dropping and "New" store into the right element, an
element edit is undone by `EditorUndoRedoManager`, and "Add Element", an element's remove button and a drag of its
handle (its signals) keep the editors; entity prototype scene drops (I021) in memory: an entity prototype scene gives
its baked entity prototype on an `EntityPrototype` field (also from a later scene record), scenes without one get
`NotAnEntityPrototypeMessage`, an untyped field refuses a scene that is a view and an entity prototype scene with the
message naming both and takes one that is either, a view field takes an entity prototype scene's view, map and
material fields refuse scenes silently; on the project's index with two baked entity prototypes, a view and their
scene records written for the case (`EntityPrototypeFieldsTakeBakedEntityPrototypeScenes`, bytes restored), the drop on a
typed field and an array element, the refusals and the untyped and view fields, other fields unchanged, no scene
loaded. The asset types of these cases are gameplay fixtures,
`QuantumUser/Simulation/EditorFixtures/`. The component type picker (`ComponentTypesArePickedByComponentName`):
`Describe` and `Choices` (taken types left out, the element's own kept, the filter ignoring case and white space), and in
a real inspector on a list with three elements the button texts, the list without the other elements' types, typing to
filter, Enter and a left click storing the prototype's full name (a right click nothing), and a saved `.tres` naming
the prototypes.

`project/tests/Editor/QuantumAssetCreateMenuSuite` (headless editor; menus cannot be clicked headless, so the cases
build the menu and emit its signals): every offered type once, no `EntityView`, no obsolete type, Unity's grouping
(printed as `[test] create menu:`); `CreateAsset` in `res://tests/Editor/` writes `SimulationConfig.tres`, then
`SimulationConfig2.tres` without touching the first, and the menu entry writes `EditorFixtureGroupB.tres`; each loads
with a fresh valid GUID, the `SimulationConfig` has Quantum's defaults, and each is in the project's index at once.
The case then deletes the files and rebuilds the index, which must have its bytes from before. It changes the
committed index for the length of that case; a run killed during it leaves its files in `tests/Editor/` (the next run
names them).

`project/tests/Editor/QuantumAssetPanelSuite` (headless editor) works on an index the builder writes in
`user://tests/asset-index/` (`IndexTestProject`) with two assets, a file with an invalid GUID, a baked entity prototype
and a view: the panel lists the error (the whole error in one cell across otherwise empty cells, error colour), the
assets with GUID text, short type and Quantum path, the bake output and the view; the GUID column fits the widest GUID
with the tree's font and margins, untrimmed, and widens with a doubled font size; the search filters by GUID, type,
path, file and an error's text, in any case; `GuidText` and `PathText` give an asset's GUID and path, a view's GUID
only, an error neither; `ClickTarget` gives the file and whether it opens, a click on the view row selects its scene in
the FileSystem dock without loading it; `Refresh` after a rebuild shows the new entries and errors, a changed file
refills on `RefreshIfIndexChanged` and when the panel is shown, an unchanged one does not; no asset file is loaded to
fill or filter. The plugin's panel is in the bottom dock and is refreshed by `RebuildProjectAssetIndex` and by its
"Rebuild Index" button. 1000 entries are filled and filtered five times, with the tree's layout after each fill
(`[asset-panel]` line). The last case clicks an asset row of the project's index, which selects the file and opens it in
the inspector.

The check's step "import writes a missing asset index and Generated/" covers a game without an index end to end: it
copies `project/` into `.check/index-import/` without the index (and without `.godot/`, `bin/`, `obj/` and
`Generated/`, apart from the built game assembly), runs `--headless --editor --import` on the copy and fails unless
the index is written with the bytes of the committed file (and `Generated/` with the committed files,
`Editor/CodeGen/README.md`). Apart from `QuantumAssetCreateMenuSuite`'s case and the three picker cases above
(`PickerFollowsIndexFileChanges`, `ViewFieldsPickAndTakeBakedViews`, `EntityPrototypeFieldsTakeBakedEntityPrototypeScenes`, which write
the file and restore its bytes), no test changes the committed index, and none deletes it.
