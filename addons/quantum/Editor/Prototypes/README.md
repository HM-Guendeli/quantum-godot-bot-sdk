# Entity prototype gizmos (`Editor/Prototypes/`)

The viewport side of the physics groups of `QuantumEntityPrototype` (`Runtime/Authoring/README.md`, "Physics on the
node"): Unity draws an entity prototype's collider and center of mass as gizmos and edits the collider with scene
handles; here the 3D viewport does it with a gizmo plugin and the 2D viewport through the editor plugin's canvas
forwarding, since Godot has no 2D gizmos. The baker's shape scaling lives here too, as it is Unity's prototype code. All
files are editor code (`#if TOOLS`). Added and removed by `QuantumEditorPlugin`.

| Class | Does |
|---|---|
| `EntityPrototypeGizmoPlugin` | `[Tool] EditorNode3DGizmoPlugin`, "Quantum Entity Physics" in the gizmo menu. Godot's 3D gizmos attach to `Node3D`s, so the gizmo sits on the entity node (a `Node3D` with a prototype node child). Draws the collider (compound entries included), the body's parametric inertia shape and a cross at the center of mass, always; with the entity node selected, handles for the sphere radius, the box extents, the capsule radius and height, the shape's position offset and the center of mass. A finished drag is one undo step on the prototype node's properties (`EditorUndoRedoManager`), a cancelled one restores them. `Attach(tree)` watches the edited tree for prototype nodes that join a `Node3D` without this gizmo (a node added in the editor, a reparent) and asks Godot again, clearing the node's gizmos first when it has others, since Godot asks the plugins only for a node without gizmos. |
| `EntityPrototypeCanvasEditor` | `[Tool] RefCounted`, the 2D counterpart. `Draw` (the plugin's forced draw over the 2D viewport) draws every prototype node under a `Node2D` in the edited scene, found in the editor group `_quantum_entity_prototypes`; with an entity node selected (`Handles`, `Edit`), `DrawHandles` and `Input` show and drag the circle radius, the box extents, the capsule size, the edge extent, the position offset and the center of mass; Escape or the right mouse button cancels a drag. Every undo history change redraws the 2D overlay, so inspector edits show at once. |
| `PhysicsHandles3D`, `PhysicsHandles2D` | The handles' positions and drags as pure functions: which properties a handle writes, where it sits, and the FP raw values a drag stores (axis handles follow the pick ray's closest point on the handle's axis in 3D, the point's projection in 2D; point handles the pick ray on the plane facing the view, or the point). Sizes do not go below zero, a 3D capsule's height not below its diameter. |
| `ShapeOutline3D`, `ShapeOutline2D` | Wireframes of shape configs as line segments, offsets and rotations as Quantum builds the shape (a capsule's direction included). A 2D polygon draws a cross at its center: its vertices are in its `PolygonCollider` asset, which the editor does not load to draw. |
| `PhysicsShapeScaling` | Unity's `ScaleShapeConfig2D/3D`, used by `PrototypeBaker`: sizes with the absolute scale per axis (largest for a sphere, circle or a capsule's radius), offsets with the signed scale, nothing for `IsScaledBySourceCollider`, sizes clamped at zero. |

**Spaces.** Gizmos and handles work in the entity node's local space with the stored, unscaled values (Quantum's 3D
axes are Godot's; in 2D, Quantum lengths times the pixels per unit, y flipped), so the node's transform applies as it
does to Godot's own collision shapes and the drawing follows every move at once. For a uniform scale that is exactly
what the bake makes; for a non-uniform one the bake follows Unity's rules (a sphere scales with the largest axis), the
drawing Godot's. The center of mass is drawn in the same space; the bake does not scale it.

**Not here.** Rotation offsets and polygon vertices are edited in the inspector (Unity has rotation handles and a
polygon vertex editor on the `PolygonCollider` asset); handles edit the top-level shape, not compound entries.

**Threads and invariants.** Editor main thread only. The classes keep no scene data between calls: the prototype
node's properties are the only state, and every handle write goes through them (`QuantumEntityPrototype._Set`), so
the inspector, undo and the bake see one value.

## How to test

```bash
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite EntityPhysicsHandlesSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite EntityPrototypeGizmoSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite EntityPhysicsBakerSuite
```

`project/tests/Baking/EntityPhysicsHandlesSuite` (headless game run): handle positions of a rotated, offset box, a
capsule, a sphere (which does not turn) and the center of mass in 3D, of a turned box and a capsule in 2D; drags along
pick rays and to points store the expected values, sizes stop at zero and a capsule's height at its diameter, a ray
along a handle's axis stores nothing, a trigger's body has no center of mass handle; the outlines pass through the
handles. `project/tests/Editor/EntityPrototypeGizmoSuite` (headless editor): the gizmo plugin finds entity nodes,
draws, and drags a box extent through a real camera's pick ray with one undo step and a cancel; the canvas editor
handles entity nodes only and drags a box extent by mouse events with one undo step, Escape cancels, a click away from
the handles is left to the 2D editor; the inspector gives the node's FP fields the FP editor and hidden fields none.
The look and feel in a windowed editor, and the gizmo of an entity node that already has other gizmos, are the owner's
editor session (T008). `EntityPhysicsBakerSuite` covers the scaling (`Editor/Baking/README.md`).
