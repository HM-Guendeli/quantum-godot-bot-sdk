# Scene baking (`Editor/Baking/`)

The baker turns scenes into the asset index's view registry and scene records, and into bake output files: a `Map`
(and its mesh `BinaryData`) per level, with its map entities, and an `EntityPrototype` per entity prototype scene. Views resolve through the baked
registry (DEC-036). Design: `docs/architecture/assets-and-baking.md` (AB), "The asset index", "Scene
authoring nodes", "Bake outputs, identity and triggers" and "Export", in the Quantum Godot repository (DEC-057, DEC-060). Editor
code, inside `#if TOOLS`, namespace `Quantum.Editor`.

| Type | Does |
|---|---|
| `QuantumSceneBaker` | `Bake(root, scenes, tresFiles)`, `BakeAll(root, sceneFiles, tresFiles)`, `StaleScenes(root)`, `MovedScenes(root, moves)`, `AssignViewGuids(sceneRoot)`, `AssignMapGuids(sceneRoot)`, `AssignPrototypeGuids(sceneRoot)`, `ListSceneFiles(directory)`, `IsSceneFile(path)` (`.tscn` or `.scn`, also used by `AssetRefProperty`), `OutputPath(root, guid)`. Internal: `Read(scene)` and `Apply(root, bakes, tresFiles, deleteOrphans, watch)`, the two halves of a bake. |
| `StaticsBaker` (internal) | `Bake(scenePath, sceneRoot, mapNode, mode, pixelsPerUnit, map, links, errors)`: a level's static colliders into a `Map`, the bodies picked by the map's `StaticBakeMode`, and a static link per toggleable marker ("Statics"). |
| `StaticBodySettings` (internal) | What all statics of one body share: name, layer, trigger and its marker's settings; makes each `StaticColliderData`. |
| `PrototypeBaker` (internal) | `BakeMapEntities(...)`, `BakeEntityPrototype(...)`: prototype nodes into `Map.MapEntities` or an `EntityPrototype`, with their view paths; `RootPrototype`, `ComponentLists` ("Map entities and entity prototype scenes"). |
| `SceneTransforms` (internal) | `GlobalTransform(Node3D)`, `GlobalTransform(CanvasItem)`: global transforms of a scene outside the tree, for both bakers. |
| `QuantumBakeResult` | `Success`, `Errors` (one line each, naming the scene or file), `Warnings` (one line each, naming the scene; no effect on `Success`), `BakedScenes`, `RemovedScenes`, `WrittenFiles`, `DeletedFiles`, `IndexWritten`, `AssetCount`, `Elapsed`. |
| `QuantumSceneBake` (internal) | One scene as read: `IsRecorded`, `BakeTime`, `PixelsPerUnit` (as read, used and recorded), `Views`, `Outputs` (owned `QuantumAsset`s), `MapGuid`, `MapEntityViews` and `StaticLinks` (a level's), `Errors`, `Warnings`. |
| `QuantumBakeTimes` (internal) | The per-machine bake stamps (DEC-103): `PathOf(root)`, `Load(root)`, `Save(root, stamps, errors)`, `GameplayMvid` (the loaded gameplay assembly's MVID). |
| `QuantumBakeStamp` (internal) | One scene's stamp: `Time` (its bake time) and `GameplayMvid` (a level's or entity prototype scene's; null for a view scene). |
| `QuantumBakedView` (internal) | One view entry: GUID, root view path, nested paths, bind behaviour. |
| `QuantumExportPlugin` | The `EditorExportPlugin` ("Export"): bakes before export, adds the index and the indexed files, strips prototype nodes. Internal: `BeginExport(reportError)`, `AddIndexedFiles(root, reportError)`, `AddedFiles`, `Added(path)`, `StripPrototypes(sceneRoot)`. |

Paths are relative to a project root, `res://` for the game; the tests use a root in `user://`.

**Recorded paths.** The index is a project file, so the scene paths its records and views list are not trusted (S001).
The baker uses one only when it starts with the root, is a `.tscn` or `.scn` file (`IsSceneFile`) and no name below the
root is made only of dots and spaces (`..`, the forms Windows reads as `..`, `.` and empty names; `\` counts as a
separator). Any other path is never loaded or stat'ed: `StaleScenes`, `MovedScenes` and "Bake all scenes" leave it out,
and every bake reports it once, first among its errors in path order, and keeps it in the index as it is. Its GUIDs
stay claimed, so no scene can take one and the index never lists a GUID twice. Restoring the index from version control,
or deleting it and baking all scenes, removes it.

## What is baked

A scene is baked when its root node is a `QuantumEntityView` or has exactly one direct child that is one (a view
scene), when it owns a `QuantumMap` node (a level), or when its root has a `QuantumEntityPrototype` child (an entity
prototype scene). A scene can be a view scene and a level, or a view scene and an entity prototype scene, but not a
level and an entity prototype scene. A view is any
node whose script is `QuantumEntityView.cs` or derives from it, found through `Script.GetBaseScript()`: in the editor a
game's view script is not a tool script (Godot does not inherit `[Tool]`), so its node is a placeholder of type `Node`,
and the baker reads its exports with `Get`. A scene's own nodes are its root and the nodes the root owns that are not
the root of an instanced scene: a level instanced in another scene belongs to its own file, so a scene that only
instances a level is no level. The scene gets:

- for a view scene, one view entry: the view's `ViewGuid`, the scene path, the root view's path from the scene root
  (`.` or the child's name), no nested members (M2) and its `BindBehaviour`;
- for a level, a `Map` output with the map node's `MapGuid`, its settings (copied as Unity's `Apply` does,
  `Runtime/Authoring/README.md`) and the scene's statics ("Statics"), and, when the level has mesh statics, a
  `BinaryData` output with `MeshDataGuid`, filled by `Map.SerializeStaticColliderTriangles` (uncompressed) and
  referenced by `Map.StaticColliders3DTrianglesData`, as Unity's `BakeMeshes` does. Its `MapEntities` are the scene's
  prototype nodes, and their view paths go into the index's map entity views ("Map entities and entity prototype scenes");
  `Map.Scene`, `ScenePath`, `SceneGuid` and the navmesh fields keep the values of a new `Map`;
- for an entity prototype scene, an `EntityPrototype` output with the root prototype node's `PrototypeGuid`; the nested
  members' view paths become the view entry's nested paths ("Map entities and entity prototype scenes");
- a record: the scene path, the pixels per unit, the GUIDs of its outputs (none for a view scene; the map, then the mesh
  data, for a level; the entity prototype for an entity prototype scene);
- a bake time and, for a level or an entity prototype scene, the gameplay assembly's MVID, kept per machine, outside the index ("Bake
  time and staleness").

Any other scene, and a missing file, has no record: baking it removes the record it had, with its views and the map
entity views of its outputs. Errors stop that scene's bake and leave its previous record and outputs in place: a view
without a valid GUID (zero or a reserved type bit), two root views, an unknown `BindBehaviour`, two or more own
`QuantumMap` nodes (all named), a map node without a valid `MapGuid`, or without a valid `MeshDataGuid` when the level
has mesh statics, every error of the statics, a scene with a `QuantumMap` and a root prototype node, every error of the
map entities and the entity prototype ("Map entities and entity prototype scenes"), a missing dependency, a file that does not load as a scene, and a
GUID conflict. Every error names the scene and the node (its path from the scene root). The baker reads the scene file,
never the editor's open copy, and never writes a scene. The scene is instantiated without entering the tree, so none of
its scripts runs (a level's session starter would start a session).

## Statics

`StaticsBaker` follows R006 F2's table (DEC-054). The scene is walked in tree order (the root first, then each child
and its subtree); statics are collected per dimension in that order, and each one's `ColliderIndex` is its array
index, as Unity requires. The map's `StaticBakeMode` picks the bodies (DEC-148): `All` bakes every static body and
area, `MarkedOnly` only those with a `QuantumStaticCollider` child (`QuantumStaticCollider.Of`). A body's marker gives
each of its statics `StaticData.MutableMode`, `StaticData.Asset` (its user asset) and `PhysicsMaterial`, as Unity's
`MakeStaticData` and source components do (`StaticBodySettings`); a body without a marker keeps Quantum's defaults, so a
marker with default values changes no byte of the output. A body's statics are one range of collider indices; for a
toggleable marker whose body baked statics, the bake adds a static link (`QuantumStaticLink`: the marker's path relative
to the `QuantumMap` node, the first index and the count), which the runtime uses to show and hide the marker's visual
(DEC-148, `Runtime/Authoring/README.md`).

| Godot | Quantum |
|---|---|
| `StaticBody3D`, `StaticBody2D` (not `AnimatableBody3D/2D`, which derive from them) | solid statics, one per enabled shape |
| `Area3D`, `Area2D` | static triggers |
| `RigidBody*`, `CharacterBody*`, `AnimatableBody*` | not statics |
| any body on or under an entity node (a node with a `QuantumEntityPrototype` child) | not a static: it moves with the entity, whose subtree the walk skips |
| `BoxShape3D`, `SphereShape3D`, `CapsuleShape3D` | Box (half the size), Sphere, Capsule (both along local y, height with the caps) |
| `ConcavePolygonShape3D` | Mesh: its faces, equal vertices welded, faces with two equal corners left out, each triangle reversed (R006 E4), through `MeshTriangleVerticesCcw.Create` with the shape's global transform |
| `RectangleShape2D`, `CircleShape2D`, `CapsuleShape2D` | Box, Circle, Capsule (`(2 × radius, height)`) |
| `ConvexPolygonShape2D`; `CollisionPolygon2D` in `Solids` mode | Polygon: world points, counter-clockwise, recentred on the centroid; a solid outline is split as Godot splits it, with `Geometry2D.DecomposePolygonInConvex` |
| `SegmentShape2D`, `ConcavePolygonShape2D`; `CollisionPolygon2D` in `Segments` mode | Edges (a segment outline is closed, as Godot builds it) |

Bake errors, each naming the node: each fault of each marker in the scene, entity subtrees and instanced scenes
included, reported first (`QuantumStaticCollider.Faults`: a parent that is no static body, an `AnimatableBody` among
them; a marker on or under an entity node; a second marker under one body; a toggled `Visual` of a toggleable marker
that reaches no `Node3D` or `CanvasItem`); a body whose `collision_layer` has no
bit or several (the Quantum layer is the index of the one bit); a shape the table does not map (`CylinderShape3D`, `ConvexPolygonShape3D`, `HeightMapShape3D`,
`WorldBoundaryShape3D/2D`, `SeparationRayShape3D/2D`), a `CollisionPolygon3D`, a `ConvexPolygonShape2D` with fewer than
3 points, and one-way collision on a 2D shape. Disabled shapes, shapes without a `Shape` resource and a trimesh without
faces are skipped, as Godot's physics ignores them. The 2D height is not ported; `StaticData.Name` is the body's
name, `Tag` stays empty.

Coordinates go through `GodotSpace` (DEC-055): 3D one to one, 2D y up and divided by the pixels per unit the bake reads
from the setting and records (`QuantumSceneBake.PixelsPerUnit`), never `GodotSpace.PixelsPerUnit` (DEC-099). Node scale
is applied per axis, as Unity applies `lossyScale`: box extents by each axis, sphere and circle radii by the largest
axis, capsule radius by the largest cross axis and height by the y axis; polygons, edges and meshes are transformed
point by point. Global transforms are composed from the local ones as Godot composes them (a `Node3D` is relative to its
parent when that is a `Node3D` and it is not `TopLevel`, a `CanvasItem` likewise; `SceneTransforms`), because the scene
is not in the tree.

Trimesh backface collision (`ConcavePolygonShape3D.BackfaceCollision`) has no Quantum static setting and is not read.
TileMapLayer, GridMap and CSG statics wait for a later task (AB open point 9).

**Size and time.** A level of 1000 rotated boxes (I017, headless game, `Debug`, a shared machine) bakes in 0.6–0.8 s; its
`Map` file is 1.08 MB in 25,030 lines (struct arrays are property arrays, one line per field, DEC-080), and an
unchanged rebake, which compares the stored values, takes 0.8 s. No budget yet (AB open point 9).

## Map entities and entity prototype scenes

`PrototypeBaker` builds one `ComponentPrototypeSet` per `QuantumEntityPrototype` node (AB "Baking map entities and
entity prototype scenes", DEC-056, R006 F3/F5). It calls `Frame.InitStatic()` first, since `ComponentPrototypeSet.FromArray` needs
Quantum's type registry; the call only runs Quantum's static constructor, so it is the same in the editor, in a headless
game process and after an assembly reload. The prototype nodes are every node of that type below the scene root, the
scene's own and those inside instanced scenes, in tree order. An entity's components are, sorted by `FromArray`:

- copies of its list's components, made by `QuantumComponentList.CreatePrototypes` for this node (DEC-115), never the
  list's own objects; an element without a type is left out;
- a `Transform3DPrototype` for a `Node3D` parent (position, rotation as `FPQuaternion.AsEuler` degrees) or a
  `Transform2DPrototype` for a `Node2D` parent (position in units, y up, with the bake's pixels per unit; the angle
  negated, in degrees), from the parent's global transform in the scene; none for another parent;
- the physics groups the node enables for its parent's dimension (I034, as Unity's `SerializeImplicitComponents`):
  copies of the `PhysicsCollider3D` (or `2D`) with its `ShapeConfig` scaled, of the `PhysicsCallbacks3D` when the
  collider is enabled, and of the `PhysicsBody3D` when the collider is enabled and no trigger, with its
  `ParametricInertiaShape` scaled. The scale is the entity node's global scale, rounded to the nearest FP (a scale of
  one stays exact), and applies as Unity's `ScaleShapeConfig2D/3D` does (`Editor/Prototypes/PhysicsShapeScaling`):
  sizes with the absolute scale per axis (a sphere or circle with the largest, a 3D capsule's radius with the largest
  across its direction), position offsets with the signed scale, rotation offsets not at all, nothing for a config
  marked `IsScaledBySourceCollider`; sizes below zero become zero. The center of mass is not scaled;
- on a root prototype node, a `ViewPrototype` with the `ViewGuid` of the scene's root view (the self-view).

**References.** Each path of the list resolves relative to its owning prototype node (`GetNodeOrNull`). The target must
be a prototype node or a node with one; the id is `MapEntityId.Create(index)` of that entity in the bake context: the
level's map entities in tree order, or the entity prototype scene's root, then its other prototype nodes in tree order.
One shared list therefore resolves per owner, and a list made unique on a scene instance ("Editable Children", "Make Unique") bakes its
own values. A path to the owner itself (`.`) or its entity node (`..`) is the entity.

**Levels.** Every prototype node is one of `Map.MapEntities`. Its entity's view, the one `QuantumEntityView` among the
prototype node's parent and siblings, gives the map entity view: its path from the `QuantumMap` node (`../CrateA/View`),
empty when it has none. A level with map entities records them in the index's map entity views under its `MapGuid`.
Map entities get no `View` component: at runtime the view manager binds them through `MapEntityLink` (I020).

**Entity prototype scenes.** A scene whose root has a prototype node child is an entity prototype scene: that node is
the root (`Container`), the other
prototype nodes are `Nested`, the output is an `EntityPrototype` with the root's `PrototypeGuid`, indexed as
`<scene>|EntityPrototype`. The root view gives the self-view; each nested member's view path from the scene root (empty
without a view) goes into the scene's view entry, index-aligned with `Nested`. Nested members get no `View`: Unity's
bake context clears the self-view after the root (`URT:2547-2552`), and their views bind through the root's instance by
index (`EVU:686-702`, I020); with a `View` each, the manager would spawn the root's view scene once per member.

**Errors**, each naming the scene and the node, stop the scene's bake and keep its previous record and outputs:

- a path that reaches no node, or a node that is no entity (`references '<path>' (<place>), which reaches '<node>', no
  entity of the scene`); dictionary keys that reach one entity;
- a component prototype the list does not offer (`QuantumComponentList.IsNodeComponent`): a `Transform2DPrototype`,
  `Transform3DPrototype` or `ViewPrototype` (the baker adds them) or a physics collider, body or callbacks prototype (the
  node's physics groups), which only a file edited by hand holds; two components of one type in a list;
- a collider (or parametric inertia shape) whose shape is a mesh or a terrain, which only statics can have, or a
  compound entry that is a compound (`QuantumEntityPrototype.PhysicsIssues`);
- a list that keeps values the codec did not accept (an unknown type or field, a rejected value:
  `QuantumComponentList.KeptProperties`), which a bake would lose;
- two prototype nodes under one parent; two views of one entity;
- a root prototype node without a valid `PrototypeGuid`; a scene with a `QuantumMap` and a root prototype node.

**Warnings** name the scene and the nodes and do not stop its bake (`QuantumBakeResult.Warnings`, printed by the plugin
with the errors): a nested member's view in an entity prototype scene whose root has no view, as in Unity. The scene stays a valid
building block of levels, where each member is a map entity with its own view; created at runtime, its nested views
never bind, since they bind through the root's view. And the physics settings the bake leaves out, as Unity ignores
them: a group of the other dimension (or under a parent that is neither), a body or callbacks without collider, a body
on a trigger collider; and a collider without a shape type, which bakes.

**Resources and the cache.** A bake reads the scene with `CacheMode.IgnoreDeep`: the scene and every resource it
depends on (a list saved as its own file, an instanced entity prototype scene with its lists, a game's own C# resources, shapes,
textures) are loaded as new copies that Godot's cache never holds. A C# resource left in the cache with only its
wrapper is the Godot defect of X008 (`docs/known-godot-issues/godot-dotnet-collected-wrapper-reload-crash.md`): once
the GC has collected the wrapper, the next load of its path crashes, in any cache mode. Nothing the bake loads is ever
in the cache, so the bake leaves no such resource behind, and no bookkeeping of what the cache held before is needed. The bake
disposes every component list once the scene is freed, and every shape once it is read, so their wrappers are not left
to the finalizer. Resources others hold in the cache, such as those of the editor's open scenes, are not used and stay
as they are. The editor itself leaves lists there: when it closes a level, the lists of its entity prototype scenes stay cached
until their finalizers ran, and a bake that loads such a scene in that short window crashes like any other load (X022). A GDScript
is the exception to "outside the cache": Godot's GDScript cache keeps every GDScript loaded in any cache mode, so it is
cached after a bake, owned by Godot, never by a wrapper (S002). The price is that a dependency the cache already holds is read again: measured (X019, headless game,
`Debug`) at about 0.3 ms per MB, 5 ms for a scene with a 2048² RGBA texture and a mesh, 17 MB of files. Headless
Godot has no GPU, so a windowed editor adds the texture uploads to that.

## Identity, outputs and the index

**Identity.** A GUID belongs to one scene. A scene's view and output GUIDs are compared with the GUIDs just read from
the other scenes of the same bake, and with the records and views of the scenes whose file exists and that are not
baked again in it: scenes outside the bake and scenes of the bake that fail. A GUID used twice stops the bake of the
scene with an error naming both scenes
(`<scene>: the GUID <hex> of the QuantumEntityView 'View' is already used by <other>; press "New" ...`): a copied
scene file or an inherited scene carries its original's GUIDs. So GUIDs can move between scenes baked together (two
scenes that swap GUIDs after a merge, or one that takes a GUID another gives up), and a scene that stops being baked in
the same bake gives up its GUIDs. Two scenes of one bake that read the same GUID both fail, whichever had it before. A
scene that fails keeps its record, which then counts against the other scenes of the bake, so the check repeats until
no further scene fails (a scene that took a GUID from it fails too); this also holds when a scene's output cannot be
written. Errors list the scenes' read errors in path order, then the identity and write errors. A record whose scene
file is gone claims nothing: a bake that uses one of its GUIDs removes it, with its views, so no GUID is listed twice;
otherwise the next bake of the stale scenes removes it.

**Outputs** are `QuantumAsset` files `<root>QuantumUser/Baked/<GUID as 16 hex digits>.tres`. An output is written
only when the file does not already hold the same type, GUID and stored values (compared as Godot writes them), so an
unchanged bake keeps its bytes and modification time. When a scene's rebake no longer produces an output it claimed,
or its record is removed, the file is deleted: it was that scene's own. A bake writes the outputs of its accepted
scenes first, then replaces the old records of its scenes with the new ones and deletes only the dropped outputs no
record claims after that, so an output that moves between two scenes of the bake is kept. A level that loses its last
mesh static drops its `BinaryData` this way. One case is not repaired:
when an output cannot be written after another scene of the same bake wrote an output that moved from the failed
scene, both keep their old records and that file holds the other scene's content until the failed scene bakes again
(a failed scene's outputs can be partly written in any case). "Bake all scenes" also deletes every `.tres` directly in
`Baked/` that no record claims (left behind by a version control merge, for example); other files there
are left alone. View scenes have no outputs; levels and entity prototype scenes add theirs in `Read`, and the tests add a test output
to a `QuantumSceneBake` before `Apply`. Before an output is compared and written it gets the default objects a load
gives it (`AssetPropertyCodec.CreateMissingObjects`, DEC-090), such as the polygon data of a 2D static that is no
polygon: it then stores what the file loads as, and an unchanged 2D level is not written again.

**The index.** The baker owns the Views, Map entity views, Static links and Scenes sections (DEC-084). Records are
sorted by scene path, views by their scene's path, map entity views and static links by map GUID (links in bake order
within a map), so the bytes do not depend on the order scenes were baked in. A level without toggleable markers adds no
static link, so its index bytes are those of before DEC-148. The index is
saved only when one of these sections changed, or at once when it did not load (the error is reported once). Every
bake then runs `QuantumAssetIndexBuilder.Rebuild` with the given `.tres` files plus the outputs it wrote and minus
those it deleted, so a new output is indexed before the editor's file system knows it.

## Bake time and staleness

The bake time is the newest modification time (seconds since the Unix epoch, Godot's `FileAccess.GetModifiedTime`)
of the scene file and its dependencies, followed recursively through `ResourceLoader.GetDependencies` (a dependency's
UID wins over its fallback path when Godot knows it). It is not the clock time of the bake.

Bake times are per machine (DEC-103): `QuantumBakeTimes` keeps them in `<root>.godot/quantum/bake_times.json` (the
project data folder, `godot/` when `application/config/use_hidden_project_data_directory` is off), a JSON object of
scene path → stamp, sorted, written only when it changed. A stamp is `{ "time": <bake time>, "gameplay_mvid":
"<GUID>" }`; the MVID is that of the gameplay assembly (`Quantum.Simulation`) loaded when a scene with outputs (a level
or an entity prototype scene) was baked, and a view scene has none: it bakes no gameplay types. The committed index holds no time, so it
changes only when a bake's views, records or outputs do. The file lists the recorded scenes only: a removed record
drops its stamp. It is saved after the index, and only when the index needed no save or was saved, so a failed index
write never marks a scene fresh. A file that is missing or does not read as such an object counts as empty; so does a
file of the format before the MVIDs (a time per scene), which makes every recorded scene stale once (no migration,
DEC-103).

A recorded scene is stale (`StaleScenes`) when its file is gone, when this machine has no bake time for it, when it or a
dependency is newer than its bake time or missing, when the project setting `quantum/2d/pixels_per_unit` differs from
the recorded value, or when it has outputs and its stamp has no MVID or another one than the gameplay assembly loaded
now (`QuantumBakeTimes.GameplayMvid`, "Gameplay types"). Times have a resolution of one second: a change saved within the second of the previous bake's
newest file is missed by the staleness check, but not by the save trigger, which bakes every saved scene. A moved or
renamed file keeps its modification time, so a moved scene's new path is not stale; only its old path is (the file is
gone), and baking that alone removes the record. `MovedScenes(root, moves)` gives, for each move (new path → old path)
whose old or new path is recorded, both paths, so one bake records the new path with the scene's GUIDs and removes the
old one (the GUIDs move between scenes of one bake, "Identity"). A scene file exists for the baker only when every name
below the root is spelled as the directory listing spells it: where the file system ignores case (Windows), Godot's
`FileAccess.FileExists` still finds the old path after a rename that changes only the case of a scene's or a folder's
name, which would read the scene under both paths and report its GUIDs as used twice. After a fresh clone there is no
bake times file, so the first play rebakes every recorded scene once; the views and outputs come out identical and the
committed index keeps its bytes. The game template ships its index and its bake outputs in this state (DEC-105); the
check bakes a fresh copy and requires both byte for byte (`tools/README.md`, "The game template").

**Gameplay types.** A level's or entity prototype scene's outputs hold the gameplay types as they were when it was baked (component
prototypes, their fields). A C# or `.qtn` change reaches the editor only with a new assembly, after a build, so a level
or entity prototype scene is stale when the loaded gameplay assembly is not the one it was baked with, compared by MVID. Builds are
deterministic (the .NET SDK default), so a rebuild of unchanged sources keeps the MVID and makes nothing stale; any
change to the gameplay assembly does, also one that changes no baked type, and that rebake writes no file when the
outputs come out the same. Godot builds before our `_Build()` and loads the new assembly only after play has started
(DEC-108), so the plugin bakes the affected scenes after the load ("Triggers"). Until then the outputs are those of the
previous types: the first play after a build that changed gameplay types runs on them and is not cancelled (cancelling
it would only make every such play fail once); the next play has the rebaked outputs. Known limits: only
`Quantum.Simulation` is compared, so a change to the baker or codec (addon code in the game assembly) or a Quantum
engine update that leaves `Quantum.Simulation` byte-identical makes nothing stale; "Bake All Scenes" rebakes then.

**Pixels per unit.** The baker reads the setting every time (`GodotSpace.ReadPixelsPerUnit`), not
`GodotSpace.PixelsPerUnit`, which is read once per assembly load (DEC-099): in the editor a changed setting reaches
`GodotSpace` only after the next assembly reload, but it makes the recorded scenes stale at once and the rebake
records the new value. `Read` reads it once per scene into `QuantumSceneBake.PixelsPerUnit`; the 2D statics are
converted with that value (`GodotSpace.ToQuantum2D(v, pixelsPerUnit)`) and the record holds it.

## View, map and entity prototype GUIDs

`QuantumEntityView.ViewGuid` (`[Export]`, hint `quantum_guid`) is the GUID of the view's `EntityView` asset.
`AssignViewGuids(sceneRoot)` gives every view of that scene with an invalid GUID `AssetGuid.NewGuid()`: the root and
the nodes the root owns, except the roots of instanced scenes, whose views keep the GUIDs of their own files (an
instance's own nodes are owned by the instance). The editor plugin calls it in `_ApplyChanges`, which Godot runs
right before it packs a scene to save it, for every open scene; the GUID is set as a property, so it works on the
placeholders of view scripts and is saved with the scene. AB had the view assign it in `_Ready` in the editor, which
only a tool script does; a game's view script is not one. "New" in the inspector (`GuidProperty`) gives a view a new
GUID, the fix for a conflict.

`AssignMapGuids(sceneRoot)` does the same for the `QuantumMap` nodes of the scene (the same own nodes): an invalid
`MapGuid` or `MeshDataGuid` gets `AssetGuid.NewGuid()`. Both GUIDs are given at once, so a level that gains its first
mesh static later already has its mesh data GUID. `_ApplyChanges` calls it next to `AssignViewGuids`; a level instanced
in another scene keeps the GUIDs of its own file, and a copied level file is a conflict the baker reports.

`AssignPrototypeGuids(sceneRoot)` gives the root prototype node, a `QuantumEntityPrototype` child of the scene root that
the scene owns, a new `PrototypeGuid` where it is invalid; no other prototype node gets one (theirs is unused), and an
entity prototype scene instanced in the scene keeps its file's. `_ApplyChanges` calls it next to the other two; a copied
entity prototype scene is a conflict
the baker reports.

## Triggers

`QuantumEditorPlugin`:

- `scene_saved` (connected by method name, DEC-082) bakes the saved scene. Baking after the save is safe because a
  bake writes only its own outputs and the index (R006 F6). The saved scene is instantiated to look for its root view,
  also when it is not a view scene.
- `files_moved` of the FileSystem dock (connected by method name), which it emits for every file it moves or renames,
  also for each file of a moved folder, once the file is at its new path: the plugin keeps the move (new path → path
  before the first pending move, so a file moved twice bakes its last path) and starts the debounce timer of the index
  rebuild. When the timer fires and no scan runs (the dock has updated the dependents and rescans), it bakes
  `MovedScenes` instead of the plain rebuild, and forgets the moves. Godot gives no other signal for a move.
- `_Build()` before play: the codegen, then a bake of the stale scenes and of the pending moved scenes, then the index
  rebuild; an error in any of them, or a codegen that changed generated files, returns `false` and cancels play.
  Godot's C# build runs before `_Build()` and the new assembly is loaded after play has started, so the bake uses the
  types the editor loaded before that build (`Editor/CodeGen/README.md`, "Before play").
- After the editor loads a new game assembly (`ISerializationListener.OnAfterDeserialize` on the plugin; the gameplay
  assembly loads with it), a one-second timer, restarted by each load, bakes the same scenes as `_Build()`: the stale
  ones, which now include the levels and entity prototype scenes baked with another gameplay assembly, and the pending moved ones. It
  never bakes while the editor plays a scene, since the game process loads outputs on demand: it checks again every
  second until play stops, and also while the editor scans or a rescan is pending. Nothing stale, no bake. A bake it
  did not reach (the editor closed first) is done by the next `_Build()`.
- `_ExportBegin` of `QuantumExportPlugin` before every export: the same bake as `_Build()`, the stale scenes and the
  pending moved scenes (`QuantumEditorPlugin.BakeBeforeExport`, which takes the plugin's pending moves), then the index
  rebuild ("Export").
- "Project → Tools → Quantum → Bake Current Scene" bakes the open scene's file (a scene never saved has none: an
  error asks to save it); "Bake All Scenes" bakes every `.tscn` and `.scn` the editor's file system lists and every
  recorded scene, and deletes unclaimed outputs.
- The editor command line `--quantum-bake` (CI, `Editor/CommandLine/README.md`) runs "Bake All Scenes" in a headless
  editor once it is idle, unless the codegen at load failed or changed generated files, and quits with an exit code.

Moves the editor does not see are not baked under their new path: files moved outside the editor (a file manager, a
version control operation that moves a file but not the index), and a move whose bake has not run when the editor
closes (within the one second debounce; the pending moves are kept in memory only). "Bake All Scenes" repairs both;
otherwise the next play removes the old record.

Errors go to the editor's output with `GD.PushError` and warnings with `GD.PushWarning`, followed by a summary line
(`Quantum: baked <n> scenes ...`), which is also printed when a bake wrote or deleted a file or the index. Written or
deleted outputs rescan the editor's file system; a written index alone is updated with `UpdateFile`. Godot ignores `scan()` while a scan runs, and also
after its thread has ended but before the editor has joined it, when `IsScanning()` is already false (a
[known Godot issue](../../../../../docs/known-godot-issues/godot-editor-scan-ignored-while-scanning.md)). So the plugin
keeps the rescan pending until a `Scan()` call starts a scan, and tries again at the end of every scan
(`sources_changed`, connected by method name); the debounced index rebuild waits while it is pending, and the end of
the rescan starts it again. There are no bake settings or callbacks (AB, R006 F1).

## Export

`QuantumExportPlugin` (DEC-056, DEC-057, DEC-111) is added to the editor's export plugins by `QuantumEditorPlugin`
while it is in the tree and removed (and its wrapper disposed) when it leaves. Every export, a full one or
`--export-pack`, calls it:

- `_ExportBegin` bakes as `_Build()` does (Triggers), reporting through the export's platform
  (`BeginExport(platform)`), whose C# wrapper it does not dispose: the editor's export owns the platform, and Godot .NET
  gives every C# caller the same wrapper (DEC-129). Godot 4.7.2 gives an export plugin no way to stop the export: a
  failed bake is reported as an error message of the export (`EditorExportPlatform.AddMessage`, category `Quantum`,
  printed to the output and shown in the editor's export result), with the bake's own errors in the output as before
  play, and the export goes on with the failed scenes' previous outputs. Godot's own .NET plugin is in the same place:
  its failed `dotnet publish` does not stop a pack export either, which then exits 0 (I022's route experiment).
- It then adds the index and every file of its Assets section, authored and baked, with `AddFile`, as their bytes are on
  disk. The index is plain data, so no asset file is a dependency of anything, and a bake output written by this bake
  is not in the editor's file list yet; `AddFile` puts both into the export whatever the preset's resource filter.
  `_ExportFile` skips Godot's own copy of each of these files, so each is in the export once. Godot's text-to-binary
  conversion (`editor/export/convert_text_resources_to_binary`) therefore does not apply to them: they are exported as
  `.tres` text, which loads about 30 % slower than binary (R005 E5: 1.1 s against 0.83 s per 1000 assets of 71
  properties, on demand, once per asset). The index is a project file, so a listed path is added only when it is a
  `.tres` file under `res://` with no name made only of dots and spaces; another path, a file that cannot be read and an
  index that does not load are export errors. Asset files are read as bytes, never loaded; the index is loaded past the
  cache and disposed.
- `_CustomizeScene` removes every `QuantumEntityPrototype` node from each exported scene, the scene's own and those of
  instanced scenes, with everything under it and its embedded component list; it does not descend into a prototype
  node, and a scene root is never removed. A scene without one is returned as `null`, unchanged. A level that holds an
  override on an instanced entity prototype scene's prototype node (a list made unique, with "Editable Children") is
  exported without it: the node is gone, so Godot's pack writes no record for it, and the exported entity prototype
  scene has no such node either.
  `QuantumMap` and `QuantumEntityView` nodes stay. A view whose prototype node it removes (a view that is its own entity
  node) gets the node metadata `quantum_entity_node` (`QuantumEntityView.EntityNodeMeta`), which the game's view reads
  instead of the prototype node, so its listener scope is the editor's (DEC-124, X023); a view beside its prototype
  node gets none. The customization hash is the constant `CustomizationVersion`: Godot keeps customized scenes per hash
  and redoes only scenes whose file changed, so it is raised when the stripping changes.

Godot loads each exported scene itself (past the cache, its dependencies through it), so the plugin never disposes a
component list: external lists and instanced entity prototype scenes it loaded through the cache stay there with only their wrappers once
the export releases them, as when the editor closes a scene (DEC-130). Not exported by the plugin: the view scenes the
index lists and the scripts the asset files use; they follow the preset's filter, which with Godot's default "all
resources" exports them. External component list files are authoring data that the default filter exports too.

The end-to-end export (a pack of a game, loaded in a headless run) is not checked yet: Godot's .NET export publishes the
game self-contained, which needs the .NET runtime pack, and no package is downloaded (DEC-064).

## Invariants

- A bake never writes a scene; GUIDs are given in the editor before the save.
- A bake writes only its own outputs, the index and the per-machine bake times; it deletes only outputs its scenes no
  longer claim and, in "Bake all scenes", `.tres` files in `Baked/` that no record claims.
- The committed index holds no machine-dependent data: equal bake results give equal bytes on every machine.
- A failed scene keeps its previous record, views and outputs; the other scenes of the same bake are applied unless
  they took one of its GUIDs.
- Each GUID is listed by one existing scene, also after a bake in which GUIDs moved between scenes.
- A recorded path that is no scene file under the root is never loaded or stat'ed ("Recorded paths").
- Index files are loaded with `CacheMode.Ignore`, scenes with `CacheMode.IgnoreDeep`, and disposed (DEC-095): a bake
  leaves nothing in Godot's resource cache, neither an index, a scene nor anything a scene depends on ("Resources and
  the cache"). The wrappers of the component lists and shapes it reads are disposed, not left to the finalizer.
- `IsView` makes no script wrapper for a node whose C# script runs (every node in a game, a tool script in the editor):
  the node is its script's instance and its class answers. Godot .NET gives every C# caller the same wrapper of a
  script, so a disposed one would break game code holding it (S002). Only an editor node whose script does not run (a
  placeholder of a C# script that is not a tool script, or a GDScript) has its script chain read, from its script
  through its base scripts until it reaches the view script. The wrapper of every C# script read there is disposed,
  although it is the shared wrapper DEC-129 (as refined by S002) otherwise leaves alone: a C# script has no native owner
  (Godot's script bridge keeps it by pointer), so once the scene is freed that wrapper can be the script's last owner,
  and a script whose wrapper the GC collected breaks the next node created with it (X008, X019). GDScript wrappers are
  left alone, since Godot's GDScript cache owns every GDScript. The residual: editor tool code that holds the wrapper of
  a non-tool C# script used in a baked scene finds it disposed after the bake. Resources others hold in the cache are
  not used.

## Threads

Editor main thread: every bake, the triggers and the tests. The baker uses no `EditorInterface`, so a headless game
process can run it too (`BakedViewRegistrySuite`). A bake blocks the editor for its length (about 10 ms for a view
scene with the index rebuild, in the suites).

## How to test

```bash
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip>
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumSceneBakerSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite BakedViewRegistrySuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite PrototypeBakerSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite EntityPhysicsBakerSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumExportPluginSuite
```

`project/tests/Editor/QuantumSceneBakerSuite` (headless editor; scenes written as text into `user://tests/scene-baker/`
by `tests/Baking/BakeTestProject`): view scenes bake into entries and records (a child view of a placeholder script, a
root view), with the setting's pixels per unit and the scene's modification time in the per-machine file, none in the
index; other scenes are not recorded and a removed view drops the record; a rebake of unchanged scenes leaves the
index's bytes and write time, and the order of bakes does not matter; a fresh clone (no bake times file, every file
newer) makes every recorded scene stale and rebakes it once without writing the index, after which the file has the new
times and an unchanged rebake does not write it; a removed record drops its time; an unreadable bake times file (bad
JSON, not an object, a string, fractional or missing time, a time per scene as before the MVIDs, a bad MVID) counts as
missing; an index that cannot be saved (a folder in its
place) records no bake time; a copied view scene is an error naming both, a failed bake keeps the record, and the copy
bakes once the original is gone and removes the original's record; in one bake, a view GUID handed on, swapped view
GUIDs and swapped outputs bake (no output deleted, the index names each output's new scene), a duplicate fails both
scenes naming each other, a scene that fails to read keeps its GUIDs, a failure cascades to the scene that took the
failed scene's GUID, a scene that stops being baked gives up its view GUID and output, a moved view scene is not stale
at its new path and `MovedScenes` gives its old and new path (not those of unrecorded files), whose bake keeps its GUID
under the new path, a rename that changes only the case of the file (move bake) or of its folder ("Bake all") moves the
record with its GUID (it proves the case check only on a file system that ignores case, Windows; elsewhere these are
ordinary renames), and an output that cannot be written (a folder in its place) fails its scene and the scene that took
its old GUID; invalid GUIDs, two root views and an unknown bind behaviour are errors; a test output is written, kept
when unchanged, written when changed, indexed with its scene's Quantum path and deleted when dropped; "Bake all" deletes
an unclaimed output, keeps a failed scene's output and other files, and drops a deleted scene's record; staleness by a
dependency, the scene file, the pixels-per-unit setting (changed for the case and restored), a missing dependency and a
deleted scene; index records with an absolute path, a `..` path and its Windows forms (`\`, `.. `, an empty name; all reaching a view
scene), another root and a `.tres`
are not stale, not moved, reported once by "Bake all" and by a bake of one scene, kept, and never baked; `AssignViewGuids` gives the scene's own placeholder view a GUID and leaves instanced scenes and valid
GUIDs alone. Three cases use the project: saving an open scene in the editor saves a new view GUID and bakes it into the
project's index; `_Build()` bakes only the stale one of two recorded scenes and returns `false` on a bake error
(announced to the check); a view scene moved with the dock's `files_moved` (the test moves the file and emits the
signal, as a headless editor cannot drive the dock) is baked under its new path by `_Build()`, and, moved twice more,
under its last path by the debounced bake. They bake temporary scenes in `res://tests/Editor/` and remove them again;
the project's index must then have its bytes from before (a run killed during them leaves `SceneBaker*.tscn` files and
their records, which a rerun removes). The dock's own move (drag a view scene to another folder, rename it, move its
folder) is checked by hand in an editor session.

Level cases of the same suite: a level bakes into its `Map` and `BinaryData` files and record, indexed as
`<scene>|Map` and `<scene>|BinaryData`, with the map node's settings copied; removing the last mesh static deletes the
`BinaryData`; a rebake of an unchanged level, also its first bake on a machine without bake times, writes no file and
keeps every byte and write time; a copied level is a conflict naming both scenes, once per output; a pixels-per-unit
change makes a 2D level stale and its rebake converts with the new value and records it; `AssignMapGuids` gives the
scene's own map its missing GUID and leaves an instanced level alone, and a scene that only instances a level is not
baked; saving a new level in the editor saves its GUIDs and bakes it into the project's index, after which the case
removes it again (the level has no statics: saving a scene with 2D or 3D nodes makes the headless editor log a
thumbnail error from its dummy renderer, a
[known Godot issue](../../../../../docs/known-godot-issues/godot-editor-headless-scene-save-thumbnail.md)). Two levels baked back to back,
the second after the first one's scan thread has ended but before the editor has joined it (the test blocks the main
thread until `IsScanning()` is false), where the second deletes the first's map and writes its own: the plugin reports
its rescan pending, and without the test scanning, the editor's file list drops the deleted map and lists the new one,
and the debounced rebuild leaves the index with only the new map.

Prototype cases of the same suite (scenes built in code by `tests/Baking/PrototypeTestScenes`): two levels and two
entity prototype scenes bake into their records, outputs (`<scene>|EntityPrototype`), the Squad's nested view paths (`A/View`, ``) and
the levels' map entity views by map GUID, an unchanged rebake (in the other order) writes no file, and a deleted level
takes its map entity views with it; an entity prototype scene change makes the scene and the level that instances it
stale, and an external list change the level that uses it; every error of "Map entities and entity prototype scenes"
with its exact message, and a failed entity prototype bake keeps its output and record; a nested member's view in an
entity prototype scene without a root view is the warning with its exact message, and the scene bakes; a copied entity
prototype scene is a conflict naming both scenes, for its view and its output; `AssignPrototypeGuids` gives the root
prototype node alone a GUID; saving a new entity prototype scene in the editor saves the root's
GUID and no other, and bakes it into the project's index (plain `Node`s only, as above); it first waits for the
plugin's own rescan after the level case's removal, so the editor lists no deleted output.

Gameplay type cases of the same suite (the editor cannot load another gameplay assembly in a test, so the cases write
another MVID into the bake stamps): the two levels, two entity prototype scenes and a view scene bake with the loaded
MVID on the levels and entity prototype scenes and none on the view scene, and nothing is stale; another MVID (also on
the view scene) makes only the levels and entity prototype scenes stale, and their rebake writes no output and not the
index and records the loaded MVID; entries without an MVID make only the levels and entity prototype scenes stale; a
file of the format before the MVIDs makes every recorded scene stale once, and the rebake writes only the stamps. In
the project: an entity prototype scene (plain `Node`s) and a view scene
baked into the project's index, stamped with another MVID; the plugin's `OnAfterDeserialize`, called as Godot calls it
after an assembly load, schedules the bake; with a scene playing (the play state is passed in: a headless editor cannot
play a scene without a window) nothing is baked and the bake waits; the timer then bakes the entity prototype scene
with the loaded MVID and leaves the view scene alone; `_Build()` bakes an entity prototype scene stamped with another
MVID; the case removes both scenes and
the index has its bytes from before. `HotReloadCheck` covers the real reload, which calls `OnAfterDeserialize`: after
a `--no-incremental` rebuild of unchanged sources, `Quantum.Simulation` is in the new load context with the MVID it had,
and an entity prototype scene baked before the rebuild and stamped with another MVID keeps that stamp until the reload and then gets the
loaded MVID from the plugin's timer (awaited as the effect, with a timeout, not the pending timer); the check removes it
and the index has its bytes from before.

`project/tests/Baking/PrototypeBakerSuite` (headless game run; the same scenes baked into the test root in one bake and
loaded through a `QuantumAssetDB` of its index into a `FrameEmulator` with `EntityPrototypeSystem`): R006 E5's checks.
The 3D level's seven map entities have their nodes' global transforms (a parent's transform composed) and no `View`;
the Crate instance whose list was made unique bakes its own speed; a reference to the root prototype node itself resolves per
instance; the Turret's references to an entity node, a prototype node, its own entity node (`..`) and itself (`.`)
resolve; one external list shared by two Seekers resolves to each one's Mark; bodies of entities are no statics. The 2D
ship's position and angle match after the y flip. The entity created from the Squad scene with `f.Create` is an `EntityGroup` with its
two members in `Nested` order, their cross-references and the root reference, their positions and the root's
self-view; members have no `View`. Every baked `MapEntityId` of the map and the entity prototype is visited with
`AssetPropertyCodec.Copy`: none is negative (an unresolved path handle). A bake leaves no list and no game resource script
(`BakeTestResource`, saved as its own file and referenced by a level) in Godot's cache; a list and a game resource held
there from before stay cached, usable and with their reference counts. The test scenes leave nothing in the cache:
`PrototypeTestScenes.SaveAll` holds the Crate in the cache while the 3D level is packed (`PackedScene.Pack` loads
instanced scenes from there) and releases its list after it, and `StaticsTestScenes.Save` makes no wrapper for the
shapes of instanced scenes; checked under a `FinalizerGate` (the X015 review's crash). In `QuantumSceneBakerSuite`, a
rejected value in a list a bake loads is reported with the list's file, and a bake leaves no script wrapper to the GC
(`TheBakeLeavesNoScriptToTheGC`, under a `FinalizerGate`). `PrototypeBakerSuite.ScriptsHeldByGameCodeStayUsableAfterABake`:
the scripts of a view and a prototype held by game code from before a bake are still usable after it.
`project/tests/Baking/EntityPhysicsBakerSuite` (headless game run, `PhysicsTestScenes`): a rotated 3D entity scaled
by (2, 3, 4) bakes its box collider (layer, extents and offset scaled, rotation offset kept), its body (center of mass
as stored, parametric inertia box scaled) and its callbacks; a trigger keeps its collider and drops its body, a body
without collider is dropped, both with warnings; a scaled 2D
ship bakes its box, body and callbacks, and its mistaken 3D collider is a warning; a root prototype node bakes its capsule; a
mesh collider and a collider in a component list are errors naming the node.
`QuantumSceneBakerSuite.ASceneWithAGDScriptNodeIsBaked`: a view scene with a GDScript node bakes with the right view,
leaves the scene out of the cache (gated), and a GDScript held from before stays usable.

`project/tests/Baking/BakedViewRegistrySuite` (headless game run): a view scene baked into the test root resolves
through `QuantumAssetDB.TryGetView`, and the entry's root path is the scene's view, a real `ProbeView` there.

`project/tests/Baking/StaticsBakerSuite` (headless game run; levels built in code by `StaticsTestScenes` and baked into
the test root, the map loaded through a `QuantumAssetDB` of that root's index into a `FrameEmulator`):

- R006 E2/E3's rays against Godot's physics: 6 origins × 256 directions in 3D and 5 × 256 in 2D, three masks each (all,
  without layer 3, with triggers), compared by `RayComparison` with R006's tolerances (2 mm, normals 0.999); rays at
  the capsule are refereed by the exact intersection (`RayCapsuleReferee`) with both engines' points within 1 cm,
  Quantum's normals not compared in 3D (X002) and within 0.99 in 2D. The levels hold every mapped shape, rotations, a
  non-uniform scale, scaled parents, triggers and a layer-3 static. Measured (I017): 3D max 0.46 mm, normals ≥ 0.99998,
  44 mesh hits all facing the ray; 2D max 1.15 mm, normals ≥ 0.99999; capsule points within 0.7 mm (3D) and 5.8 mm (2D).
- R006 E4: the runtime triangles of trimesh statics (box rotated and scaled, sphere, tilted plane, mirrored box), loaded
  from the `BinaryData`, all face outward (4122 triangles).
- Every error names its node, in tree order; map node errors (two maps, no map GUID, no mesh data GUID).
- Only enabled shapes of static bodies and areas are statics, in tree order, with their layer and trigger flag.
- A shape saved as its own `.tres` and a shape inside an instanced scene, both in Godot's cache and held by the test,
  are baked, and the bake leaves the test's wrappers usable.
- `QuantumMap.Find` and the session starter's map (`Runtime/Authoring/README.md`). The session loads its assets through
  `QuantumAssetDB.Global`, which reads the project's committed index, so the starter level's bake is committed as plain
  fixtures, `tests/Assets/LoaderFixtures/StarterLevelMap.tres` and `StarterLevelMeshData.tres`, which the index lists
  like any asset. One case bakes the same code-built level (`StaticsTestScenes.StarterLevel`) into the test root with
  the fixtures copied to its output paths: the bake must keep them byte for byte. Godot names a script reference in a
  saved file after the file's path, so a second save elsewhere could not be compared byte for byte. When the level or
  the baker changes on purpose, the case leaves the new bake in `user://tests/starter-level-bake/` and its message says
  which file to copy over which fixture (then rebuild the index). The starter case saves the level into the test root
  only and disposes `Global` first; no case writes into the project.

`project/tests/Baking/StaticColliderMarkerSuite` (headless game run; levels built in code, baked into the test root,
the map read from its output file):

- Mode `All`: every body bakes in tree order; a marked 3D body's box and trimesh, a marked area's sphere and a marked 2D
  outline's three edges carry the marker's mutable mode, physics material and user asset; unmarked bodies keep the
  defaults; an area stays a trigger.
- Mode `MarkedOnly`: only the marked bodies, their collider indices from 0, the trimesh at its index.
- A default marker on every body, in either mode, rebakes the unmarked level with no file written (byte-equal).
- Toggleable markers get one static link each in the index, in bake order, with their body's first index and count, in
  both modes; immutable and unmarked bodies get none.
- Each marker fault is one error naming the marker, in tree order: a `Node3D`, `AnimatableBody3D`, `RigidBody3D` and
  `Node2D` parent, a second marker on one body, a marker under an entity node and one on an entity node, a toggled
  visual that is no visual.

`project/tests/Editor/QuantumExportPluginSuite` (headless editor, no export runs; the cases call the plugin's steps as an
export does): the editor plugin registered it, it customizes scenes, its hash is the constant; each scene is customized
as Godot's export does it (loaded past the cache, instantiated with its edit state, customized, packed again): the
Crate and Squad entity prototype scenes lose their one and three prototype nodes and keep their views and nested members, the saved
file holds no prototype node and no list; the 3D level, whose `CrateA` holds a list made unique, loses all seven prototype
nodes and that override and keeps its map node, instances and entity nodes, and, with the exported Crate in the source's
place, instantiates without an error or a warning; the self-view level's `Hub`, a view that is its own entity node and
in the editor a placeholder, gets the marker and no other node does, nor the Squad's views beside their prototype
nodes; a view scene is returned as `null` and the 2D level is customized; the plugin adds the index, then every indexed file in index order (an authored asset and four bake outputs), skips only
Godot's copies of these, and forgets them at the export's end; a missing file, a `..` path and a path that is no `.tres`
are errors and are not added, and a missing index is an error that adds nothing; `BeginExport` bakes a stale scene and
a scene moved with the dock's `files_moved` under its new path, adds the project's index, and reports a bake error
(announced to the check) as one error message of a test-owned `EditorExportPlatformExtension`, category `Quantum`,
whose wrapper stays valid, the scene keeping its record. Its project scenes
(`res://tests/Editor/Export*.tscn`) are removed again and the index must have its bytes from before.

The menu entries are checked by `QuantumEditorPluginSuite`.
