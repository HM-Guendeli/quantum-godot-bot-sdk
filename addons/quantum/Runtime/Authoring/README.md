# Scene authoring (`Runtime/Authoring/`)

The nodes a developer puts into Godot scenes so the baker can turn them into Quantum assets: levels and their statics
(with the static collider marker), entities and entity prototype scenes. They live in `Runtime/`, not `Editor/`, because scenes name
their scripts in editor play and in exports. Design: `docs/architecture/assets-and-baking.md` (AB), "Scene authoring nodes", "Baking statics" and "Bake
outputs, identity and triggers", in the Quantum Godot repository (DEC-054..DEC-057). The baker itself is
`addons/quantum/Editor/Baking/` (its own `README.md`).

## Entity prototypes and component lists

An entity in a scene is one `QuantumEntityPrototype` node under the entity's node, referencing one
`QuantumComponentList` resource that holds all its explicit component prototypes. The list is embedded in the scene or
an external `.tres`, shared by several nodes or not, as the developer chooses. There is no node or resource per
component and no generated code of ours: the list is edited through the asset property codec
(`Runtime/Assets/README.md`).

| Class | Does |
|---|---|
| `QuantumEntityPrototype` | `[Tool, GlobalClass] Node, ISerializationListener`. `Components` (`[Export] QuantumComponentList`), `PrototypeGuid` (`[Export]`, hint `quantum_guid`; the `EntityPrototype` a root prototype node bakes to, assigned to the root prototype node when the scene is saved, `QuantumSceneBaker.AssignPrototypeGuids`), `Transform` (`[Export]`, on: the `Node2D`/`Node3D` parent's transform is baked; off: no transform and no physics, the groups hidden, as Unity's transform mode None), and the physics groups below (`PhysicsCollider3D`, `PhysicsBody3D`, `PhysicsCallbacks3D` and the `2D` ones, also as C# properties, null while disabled). `_GetConfigurationWarnings`: another prototype node under the same parent, and physics settings that do not bake as they read (`PhysicsIssues`). No `_Ready`, no processing: it does nothing in a game run and is removed from exported scenes (I022); in the editor `_EnterTree` puts it into the group `_quantum_entity_prototypes`, which the 2D drawing reads. |
| `QuantumEntityPrototypePhysics` (internal) | The codec root of the physics groups: one field per group, null while disabled. |
| `PhysicsShapeFields` (internal) | Unity's rules for which shape config fields the inspector shows per shape type, and which shape types an entity can have. |
| `QuantumComponentList` | `[Tool, GlobalClass] Resource, ISerializationListener`. Codec root `Components`, a `ComponentPrototype[]`: properties `Components/count`, `Components/<i>/__type`, `Components/<i>/...`. `Components` (the edited objects), `CreatePrototypes(resolve)` (the baker's copies, below), internal `KeptProperties` (the names of the values kept verbatim, which the baker refuses). Not an `AssetObject`: no GUID, not indexed. |
| `QuantumComponentListValues` (internal) | The codec root: one `[SerializeReference] ComponentPrototype[] Components`. |

**Physics on the node.** The components Unity's `QuantumEntityPrototype` edits on itself (I034) are node properties,
one inspector group per Quantum component, each with an enable checkbox on its header (`PropertyHint.GroupEnable`):
`PhysicsCollider3D`, `PhysicsBody3D` and `PhysicsCallbacks3D` under a `Node3D` parent, `PhysicsCollider2D`,
`PhysicsBody2D` and `PhysicsCallbacks2D` under a `Node2D`. The fields are the engine prototypes' own, through the codec
(FP, asset reference and enum editors as in a list), and are stored as `PhysicsCollider3D/ShapeConfig/BoxExtents/X = ...`
only while the group is enabled; the checkbox (`<group>/Enabled`) is an editor property, never stored, and the first
stored value of a group enables it on load. Enabling a group gives the engine prototype's defaults (DEC-090). As Unity's
`ShapeConfigDrawer` does, the inspector shows only the fields of the picked shape type (the sphere radius of a sphere,
the extents and rotation offset of a box, the entries of a compound, ...) and the explicit inertia or parametric
inertia shape of the picked inertia mode; the others stay stored. A shape type lists no mesh or terrain (statics only),
an entry of a compound no compound, and `IsPersistent` is read-only. A group of the other dimension is listed only while
it is enabled, with a warning, so it can be switched off and nothing is lost silently. The values survive an editor
assembly reload (`ISerializationListener`, as the list). A rejected value is an error naming the node and is dropped:
the engine prototypes always compile, so nothing needs keeping verbatim. In the editor a changed value updates the
warnings and asks the `Node3D` parent to redraw its gizmos. The bake, the scaling and the warnings it reports are the
baker's (`Editor/Baking/README.md`); the viewport gizmos are `Editor/Prototypes/`.

**Implicit components.** The baker adds a `Transform3D` for a `Node3D` parent, a `Transform2D` for a `Node2D` parent
and, on a root prototype node alone, a `View` with the GUID of the scene's root `QuantumEntityView` (the self-view); map entities
and nested members get no `View`, as in Unity (`Editor/Baking/README.md`, "Map entities and entity prototype scenes").
The list therefore offers every concrete component prototype of `QuantumTypeTable` (engine and
gameplay) except `Transform2DPrototype`, `Transform3DPrototype` and `ViewPrototype`, and except the physics collider,
body and callbacks prototypes, which the node edits. `Transform2DVerticalPrototype` stays listed: Godot gives nothing
it could be taken from; so do the navmesh prototypes (Quantum's navmesh is not supported, DEC-009). A file edited by
hand that names one of the types left out keeps it, and the baker refuses it with an error naming the node and the type
(`QuantumComponentList.IsNodeComponent`).

**Editing.** Godot's default inspector edits the list: an array with a type per element, FP, GUID and asset
reference fields with the M1 editors (`quantum_fp`, `quantum_guid`, `quantum_asset_ref:<T>`), an `EntityPrototypeRef`
as its struct (a picker on `Asset`, `InnerAssetId` as a number; AB open point 8). A `ComponentPrototypeRef` field is the
codec's error and is left out. A new element gets DEC-090's defaults: no null `[Serializable]` class field.
The editor picks an element's type by component name, as the DSL writes it (`PlayerLink`, `PhysicsJoints3D`), in a
list with a filter field (`ComponentTypeProperty`, `Editor/Assets/README.md`); `__type` stores the prototype's full
name (`Quantum.Prototypes.PlayerLinkPrototype`). The name is the type of the
prototype's `[Prototype]` attribute, as `ComponentPrototype.PrototypeTypeToComponentType` reads it (internal
`ComponentTypes`, `ComponentName(prototype)`). The `__type` property keeps its enum hint of prototype names, Godot's
dropdown wherever the picker is not there.

**Entity references.** The list uses the codec's entity-reference mode with its own `EntityReferencePaths`: every
`MapEntityId` is a `NodePath` property, and every array, list or dictionary key or value array of them an
`Array[NodePath]`, wherever it sits (component fields, struct and class members, elements, dictionary keys and
values). The `NodePathValidTypes` hint asks Godot's picker for `QuantumEntityPrototype` nodes only; which base node
the picker uses, whether it honours the hint and whether Godot updates the paths when an entity node is renamed or
moved are open until the owner's editor session (T008, AB open point 4). The paths are stored as
authored, relative to the owning prototype node, and are not resolved here, so one shared list resolves per owner. In
the edited objects a `MapEntityId` holds a handle of its path, never a map entity.

**The baker's API.** `CreatePrototypes(Func<string, string, MapEntityId> resolve)` returns deep copies of the
components for one owning prototype node, index-aligned with `Components` (null where an element has no type yet).
It calls `resolve(path, place)` for every entity reference with a path: the path as authored (`NodePath` text) and the
property it fills (`Components/2/Target`, `Components/2/Others/1`, `Components/0/Table/keys/0`; the codec's
`AssetPropertyCodec.Copy`). Its return value fills that place; an empty path stays `MapEntityId.Invalid` without a
call. A dictionary whose keys resolve to the same entity throws `ArgumentException`. Resolution rules and bake errors
(a path that reaches no entity, kept values, an explicit transform or view) are the baker's (`Editor/Baking/README.md`,
"Map entities and entity prototype scenes").

```csharp
// The baker's own lookup: the index of the entity the path reaches in this bake, or a bake error naming node and place.
var prototypes = node.Components.CreatePrototypes((path, place) => EntityIdOf(node, node.GetNodeOrNull(path), place));
```

**Overrides on scene instances.** One value differs on one scene instance by making the instance's list unique: in
the level, enable "Editable Children" on the instance (Godot stores properties of an instance's inner nodes only
then), select its prototype node and use "Make Unique" on `Components`. The level then stores that instance's own list
as a sub-resource; the other instances keep the entity prototype scene's. This is the cost DEC-056 accepted.

**Invariants.** A value the codec does not accept (a component type that no longer compiles, a renamed field, a value
out of range, a path where none fits) is kept verbatim, listed as storage-only and written back; an unknown property is
a warning, a rejected value an error naming the resource. While a file loads the path is not known yet, so the report
waits for the end of the frame, or for the wrapper's `Dispose`, whichever comes first: a bake disposes the lists it
loads before the frame ends, and its reports still name the file (X019). Type
names resolve only through `QuantumTypeTable`. Before an editor assembly reload the list saves its codec values in a Godot
`Dictionary` and rebuilds its objects and path table from them after it; the node's exports are Godot data.

**Lifetime in the editor.** A list is a tool script, so in the editor it is a C# object. When the editor frees the
scene that holds it (closing a level or an entity prototype scene, with or without a save), its wrapper is its last owner, and it stays
in Godot's cache until the GC collected the wrapper and the finalizer ran. A load of its scene or file in between
crashes the editor: a Godot defect (`docs/known-godot-issues/godot-dotnet-collected-wrapper-reload-crash.md`, X022)
that no code of ours can close for resources the editor owns. Our own code never leaves a list there: the baker
disposes every list it loads (DEC-128), and tests that pack scenes release theirs (DEC-129).

**Threads.** Main thread, or the thread that loads the resource; one thread at a time. `CreatePrototypes` is
Godot-free apart from its caller's resolver.

## `QuantumMap`

A `[Tool, GlobalClass] Node` that makes its scene a level. The baker turns the level into a `Map` asset with the
scene's statics and, when it has mesh statics, a `BinaryData` asset with their triangles
(`Editor/Baking/README.md`, "What is baked").

| Member | What |
|---|---|
| `MapGuid`, `MeshDataGuid` | `[Export]` `long`, hint `quantum_guid`: the GUIDs of the baked `Map` and `BinaryData`. |
| `UserAsset` | `[Export]` `long`, hint `quantum_asset_ref:Quantum.AssetObject`: `Map.UserAsset`. |
| `WorldSize` (256), `BucketsCount` (16), `BucketsSubdivisions` (8), `BucketingAxis` (`X`), `SortingAxis` (`Y`) | `[Export]`s with Unity's defaults (`QuantumMapDataSettings`), copied into the map. |
| `SceneMeshCellSize` | `[Export]` `long`, hint `quantum_fp`: the `FP` raw value, default 4. |
| `StaticBakeMode` | `[Export]` `QuantumStaticBakeMode`: `All` (default) bakes every static body and area, `MarkedOnly` only those with a `QuantumStaticCollider` (DEC-148). A bake setting; the `Map` has no such field. |
| `Find(AssetGuid map)` | Static: the node in the tree whose `MapGuid` is `map`, or `null`. Of two such nodes the one that entered first. |
| `IsStaticEnabled(QuantumStaticCollider marker)` | Whether a toggleable static of the level is enabled, as shown: in the predicted frame of the last view update, the marker's start state before the first; `true` for an immutable marker. After the first update, a toggleable marker the bake did not link to this level throws `ArgumentException`. |
| `UpdateStatics(Frame, QuantumAssetDB)` (internal) | Called by the `EntityViewManager` on each view update with the predicted frame while it plays this map: resolves the static links from the registry once (`StaticColliderLink`, one per marker; a missing marker or visual is logged then), reads each body's enabled bits (any enabled is enabled; the baked start state while the physics engine does not track the map yet), writes the visual and emits the marker's signal on a change. Allocates nothing once resolved. |
| `Apply(Map)` (internal) | Copies the settings into a map, as Unity's `Apply` does without the navmesh fields; the baker calls it. |

Not ported: Unity's navmesh grid fields (DEC-009; the `Map` keeps the values a new `Map` has) and
`CompressSceneMesh` (the triangles are stored uncompressed). `Map.Scene`, `ScenePath` and `SceneGuid` stay empty: the
engine does not read them, and a game finds its level's node with `Find`.

**GUIDs.** The editor plugin gives an invalid `MapGuid` or `MeshDataGuid` (zero, or a reserved type bit set) a new GUID
in `_ApplyChanges`, which Godot calls right before it saves a scene, for the map nodes the scene owns
(`QuantumSceneBaker.AssignMapGuids`). A level instanced in another scene keeps the GUIDs of its own file. "New" in the
inspector gives a copied level its own GUIDs, the fix for a conflict the baker reports.

**The session starter.** `QuantumSessionStarter.Map` names the level's map node; the starter puts its `MapGuid` into the
session's `RuntimeConfig.Map`, and fails the start with a message naming the level when the asset index does not list
that GUID as a map (the level is not baked; `Runtime/README.md`, "The session starter").

## `QuantumStaticCollider`

A `[Tool, GlobalClass] Node`, the child of a `StaticBody2D/3D` or `Area2D/3D`, that marks the body as a Quantum static
and holds Unity's static collider settings (`QuantumStaticColliderSettings`, DEC-148). The baker copies them into every
static the body's shapes bake into (`Editor/Baking/README.md`, "Statics"); in the map's `MarkedOnly` mode only marked
bodies bake.

| Member | What |
|---|---|
| `MutableMode` | `[Export]` `PhysicsCommon.StaticColliderMutableMode`, default `Immutable`: `StaticColliderData.MutableMode`. |
| `PhysicsMaterial` | `[Export]` `long`, hint `quantum_asset_ref:Quantum.PhysicsMaterial`: each static's `PhysicsMaterial`; none is the config's default material. |
| `UserAsset` | `[Export]` `long`, hint `quantum_asset_ref:Quantum.AssetObject`: `StaticColliderData.Asset`. |
| `Of(Node body)` (internal) | Static: the body's first marker child, whose settings it bakes with, or `null`. |
| `IsStaticBody(Node)` (internal) | Static: a `StaticBody2D/3D` or `Area2D/3D` and no `AnimatableBody2D/3D`. |
| `ToggleVisual` | `[Export]` `bool`, default off: for a toggleable static, show `Visual` while it is enabled and hide it while it is disabled, in the predicted frame. |
| `Visual` | `[Export]` `NodePath`, hint `Node3D,CanvasItem`: the visual `ToggleVisual` shows and hides; empty is the body. |
| `EnabledChanged(bool enabled)` | Signal: the toggleable static's enabled state in the predicted frame changed (after the visual was written). The state starts at the mutable mode's, so a static that starts disabled emits nothing until it is enabled; a misprediction emits the change and its revert. |
| `Faults()` (internal) | The faults as sentences: a parent that is no static body, a parent or ancestor that is an entity node (`QuantumEntityPrototype.IsEntityNode`), a marker after the first under one body, a toggled `Visual` of a toggleable marker that reaches no `Node3D` or `CanvasItem`. `_GetConfigurationWarnings` returns them; the baker reports each as an error naming the marker. |

`Trigger` is not a setting: an `Area` bakes triggers, a `StaticBody` solids, as without a marker. Unity's 2D `Height`
and the mesh's `SmoothSphereMeshCollisions` are not ported (DEC-054's rule). The node has no `_Ready` and no
processing and stays in exported scenes. Main thread only.

**Toggleable statics (DEC-148).** The bake writes a static link per toggleable marker into the asset index (its path
relative to the `QuantumMap` node, its body's first collider index and count). The level's `QuantumMap` follows those
statics in the predicted frame (`UpdateStatics`, driven by the view manager) and answers `IsStaticEnabled`; the marker
shows and hides its visual and emits `EnabledChanged`. Polling the predicted frame keeps it right through rollbacks,
late joins and levels found later. The baked map only: a dynamic map has its own GUID and no links (R010 F3).
`StaticColliderLink` (internal) is the map node's state per marker: marker, visual, dimension, range, state shown.

### Threads and invariants

- Main thread only: `Find`, `_EnterTree` and `_ExitTree` share one static list, in the editor and in the game.
- Each node in the tree is in the list once, in the order it entered; a node leaves it in `_ExitTree`.
- A node that enters with a valid `MapGuid` another node in the tree already has logs one error naming both nodes
  (`Find` keeps returning the first); an invalid GUID is a level not saved yet and is not checked.
- The node has no processing and no `_Ready`. It stays in exported scenes, where `Find` serves the view manager's map
  entity views (M2) and the view manager drives `UpdateStatics` for its toggleable statics.
- A static link's visual is written on the first update after the links are resolved and then only when the state
  changes; the signal is emitted only on a change from the state shown before.

### How to test

```bash
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip>
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumComponentListSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumEntityPrototypeSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumComponentListEditorSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite HotReloadCheck
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite StaticsBakerSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite StaticColliderMarkerSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite StaticColliderVisualSuite
```

`project/tests/Authoring/`: `QuantumComponentListSuite` (the offered types without implicit and node physics components; the
component names of the type picker and their prototypes, both ways, unique and in name order; the editors' hints
and node paths inside a list; DEC-090 defaults for a new element; a list with every component prototype of the fixtures
and the engine, entity references included, through a saved scene, embedded and as an external `.tres` shared by two
nodes; `CreatePrototypes` for two owners of one list; a list made unique on one of two scene instances keeps its values
after save and reload, the other keeps the entity prototype scene's, with that scene held in Godot's cache while the level is packed and
its list released after it, so no list stays there with only its wrapper; kept values; the `ComponentPrototypeRef` error) and
`QuantumEntityPrototypeSuite` (no processing, the exports, the configuration warnings; the physics groups per parent,
enabling with the engine's defaults, the fields Unity shows, a save and a load with disabled groups storing nothing,
the physics warnings and errors).
`tests/Editor/QuantumComponentListEditorSuite` (an editor suite) opens a level that instances an entity prototype scene with an embedded
and an external list, closes it, with and without saving it first, and pins the lifetime above under a
`FinalizerGate`: the lists stay cached with collected wrappers until their finalizers ran, while the entity prototype scene's native
resource and its placeholder of a non-tool C# resource leave the cache with the scene; it never loads in that window,
and opens the level again only after it. The codec's entity-reference
mode itself is tested by `tests/Assets/AssetPropertyCodecSuite`. `tests/Editor/HotReloadCheck` holds a list and a scene
with a prototype node and its collider across an editor rebuild. The look and feel in a windowed editor (the type picker,
the field editors, the physics groups and their checkboxes, and node-path picking in embedded and external lists) is
the owner's editor session, T008 (AB open points 4 and 5).

`project/tests/Baking/StaticsBakerSuite` (headless game): `Find` after enter and exit, and with a duplicate GUID (one
announced error); a starter with `Map` set starts a local session whose frame runs the baked map with its statics and
mesh triangles (the level's committed bake, `tests/Assets/LoaderFixtures/StarterLevel*.tres`); a starter whose map is
not baked fails its start once, naming the level. The bake of levels is listed in `Editor/Baking/README.md`.

`project/tests/Baking/StaticColliderMarkerSuite` (headless game): the marker's exports and defaults, the map's default
mode, and a configuration warning for each fault (a toggled visual that is no visual included) and none under each of
the four body types; the bake cases are listed in `Editor/Baking/README.md`.

`project/tests/Views/StaticColliderVisualSuite` (headless game, editor build: it bakes its level): local sessions with
Quantum's physics systems on a level with toggleable 3D and 2D statics, toggled by a test system. Visuals follow the
predicted frame, the signal fires once per change, `IsStaticEnabled` gives the state; a body stays enabled while one of
its statics is; a static that starts disabled is hidden from the first view update; a held predicted frame (a
misprediction) shows the earlier state and then the current one again; a level that enters the tree after the toggles
shows the current state and signals the differences; a missing marker, a missing visual and a range outside the map
are logged once each.
