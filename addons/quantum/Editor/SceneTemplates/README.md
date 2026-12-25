# Entity scene templates (`Editor/SceneTemplates/`)

"Create New → Quantum Scene" in the FileSystem dock: Unity's entity items of "GameObject → Quantum"
(`QuantumEditorObjectFactory`, its default XZ variants), each writing an entity prototype scene. All files are editor
code (`#if TOOLS`); the menu is added and removed by `QuantumEditorPlugin`.

| Class | Does |
|---|---|
| `QuantumSceneCreateMenu` | `[Tool] EditorContextMenuPlugin` in the FileSystem dock's create slot: the "Quantum Scene" submenu with Unity's `2D` and `3D` submenus and "Node (No Transform) Entity" (Unity's "Empty Entity"). An item creates its template in the folder, selects it and opens it. |
| `QuantumSceneTemplate` | One item: its submenu, label, file name, tooltip and the builder of its node tree. |
| `QuantumSceneTemplates` | Internal static. `All`, the items in menu order, with the builders of Unity's items; `CreateScene(folder, template)` writes `<Name>.tscn` (`<Name>2.tscn`, ... when it exists), with GUIDs on its views and root prototype node as an editor save gives them, and bakes it. |

## The templates

Every scene has a root entity node with a `Prototype` (`QuantumEntityPrototype`) and a `View` (`QuantumEntityView`)
child, and the visual of Unity's item. Unity's transform mode is the root's type: `Node` none, `Node3D` 3D, `Node2D` 2D.

| Item | File | Root | Prototype node | Visual |
|---|---|---|---|---|
| 2D → Sprite Entity | `SpriteEntity2D` | `Node2D` | nothing | `Sprite` `Sprite2D`, no texture |
| 2D → Quad Entity | `QuadEntity2D` | `Node2D` | `PhysicsCollider2D` box, extents 0.5 | `Polygon` `Polygon2D`, a square of 1 unit |
| 2D → Circle Entity | `CircleEntity2D` | `Node2D` | `PhysicsCollider2D` circle, radius 0.5 | `Polygon` `Polygon2D`, a circle of radius 0.5 unit, 32 points |
| 2D → Capsule Entity | `CapsuleEntity2D` | `Node2D` | `PhysicsCollider2D` capsule, size 1 × 2 | none (Unity removes the capsule's mesh) |
| 3D → Box Entity | `BoxEntity` | `Node3D` | `PhysicsCollider3D` box, extents 0.5 | `Mesh` `MeshInstance3D`, `BoxMesh` |
| 3D → Sphere Entity | `SphereEntity` | `Node3D` | `PhysicsCollider3D` sphere, radius 0.5 | `Mesh`, `SphereMesh` |
| 3D → Capsule Entity | `CapsuleEntity` | `Node3D` | `PhysicsCollider3D` capsule, radius 0.5, height 2 | `Mesh`, `CapsuleMesh` |
| 3D → Character Controller Entity | `CharacterControllerEntity` | `Node3D` | `PhysicsCollider3D` sphere, radius 0.5, offset (0, 0.5, 0); list: `CharacterController3D`, no config (the default one) | `Mesh`, `SphereMesh` at (0, 0.5, 0) |
| 3D → Ragdoll Entity | `RagdollEntity` | `Node3D` | see `Editor/Ragdolls/README.md` | skinned mesh |
| Node (No Transform) Entity | `NodeEntity` | `Node` | nothing | none |

Godot's primitive meshes at their default sizes are Unity's primitives (cube 1 × 1 × 1, sphere radius 0.5, capsule
radius 0.5 and height 2). Unity's flat quad and circle meshes are `Polygon2D`s, sized in pixels with the project
setting `quantum/2d/pixels_per_unit` when the scene is made. Other values are the engine prototypes' defaults, as a
ticked physics group gives them. The Node entity has no transform, as Unity's "Empty Entity": a transform is optional in Quantum.

Unity's static collider items and "Convert Colliders" make no entity scene and have no item.

**Threads.** Editor main thread.

## How to test

```bash
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumSceneCreateMenuSuite
```

`project/tests/Editor/QuantumSceneCreateMenuSuite` (headless editor): the menu's items in Unity's submenus, each with
its template and a tooltip; per entity item, the scene written into `res://tests/Editor/` under the item's name, with
its root type and visual, baked into the project's index, and a fresh read that bakes it without error or warning into
an entity prototype whose container has exactly the expected components and values; each case removes its scene once
the editor's file system is idle, and the index has its bytes from before. "Ragdoll Entity" is
`QuantumRagdollMenuSuite`'s (`Editor/Ragdolls/README.md`). How the menu shows in the dock is the owner's editor session.
