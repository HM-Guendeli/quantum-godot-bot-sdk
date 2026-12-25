# Ragdoll builder (`Editor/Ragdolls/`)

Builds the limbs of a ragdoll scene from a humanoid `Skeleton3D`: right-click the skeleton in the Scene dock, then
"Quantum → Build Ragdoll". The port of Unity's `QuantumRagdoll` builder (Quantum 3.1.1: the body measured in the hips
space, the chest box and its joints' anchors in the chest space, the hips required, drag on every limb), without
Unity's parts filter, physics material, automatic rebuild and per-limb override tracking: one build, which overwrites.
The runtime side, how limb views make the bones follow, is `Runtime/Views/README.md`, "Ragdolls". It also builds the
"Ragdoll Entity" template, Unity's "Quantum → 3D → Ragdoll Entity": FileSystem dock, "Create New → Quantum Scene →
3D → Ragdoll Entity" (the menu and the file are `Editor/SceneTemplates/`). All files are editor code (`#if TOOLS`);
the menu is added and removed by `QuantumEditorPlugin`.

| Class | Does |
|---|---|
| `QuantumRagdollBuilder` | Internal static. `Build(root, skeleton, errors)` returns a new `RagdollLimbs` `Node3D` (not in the tree) with one limb node per built bone, or null with an error line. |
| `QuantumRagdollMenu` | `[Tool] EditorContextMenuPlugin` in the Scene dock's slot: the "Quantum" submenu with "Build Ragdoll" when one `Skeleton3D` is selected. `Build(root, skeleton, undo)` applies a build to the edited scene's root as one undo action. |
| `QuantumRagdollTemplate` | Internal static. `Build(parent, name)` returns the template's node tree (out of the tree, owned by its root, no GUIDs); `QuantumSceneTemplates.CreateScene` writes it as `RagdollEntity.tscn` (numbered when it exists), with GUIDs, and bakes it. |

## The template

`RagdollEntity`, a `Node3D` root with `Prototype` and `View` (a plain `QuantumEntityView`), `Skeleton` (every bone
of `SkeletonProfileHumanoid` at its reference pose) and `RagdollLimbs`
from a build. The skeleton's `Mesh` is a skinned `ArrayMesh` built from the limbs' collider shapes (low-poly box,
sphere and capsule primitives, one surface per limb, every vertex weighted fully to its limb's bone), so it shows what
collides and keeps the file small. The views and the root prototype node get GUIDs as an editor save gives them, and the
scene is baked at once, so a system can create it right away. The builder reads global transforms, so `Build` adds the
root to a node in the tree while the limbs are built.

## What a build makes

The ragdoll scene is the edited scene: its root (a `Node3D`) is the root entity, the skeleton sits anywhere below it.

- **Bones.** Found by Godot's humanoid names (`SkeletonProfileHumanoid`; retarget the model to it on import): `Hips`
  (required), `Chest`, `Head`, `Left/RightUpperArm`, `Left/RightLowerArm`, `Left/RightUpperLeg`, `Left/RightLowerLeg`.
  A forearm reaches to `<Side>IndexDistal`, else `<Side>Hand`; a lower leg to `<Side>Toes`, else `<Side>Foot`, as
  Unity picks them. As in Unity, an arm needs the chest, a forearm the hand, a lower leg the foot; missing shoulders or
  legs use Unity's default positions for the measures.
- **Limb nodes.** `RagdollLimbs` under the root, at the root's origin, holds one `Node3D` per limb, named after its
  bone, in Unity's order: hips, chest, head, right arm, right forearm, left arm, left forearm, right leg, right lower
  leg, left leg, left lower leg (the entity prototype's `Nested` order). Each sits at its bone's global rest pose (rotation and
  origin, its scale the root's), as "Place Limbs at Bones" places it, and has a `QuantumEntityPrototype` `Prototype`
  and a `QuantumRagdollLimbView` `View` (`Skeleton`, `Bone`, `BoneOffset`, target the limb node). The container never
  moves, so the limbs stay siblings as the limb views require.
- **Shapes** (the prototype node's physics groups, in the limb node's space; lengths measured on the skeleton are
  divided by the limb node's scale, as Unity divides by the lossy scale, and the bake scales them back). The spine
  runs from the middle of the legs through the chest bone to the middle of the shoulders, and the middle of the body
  lies half the spine up the line from the legs to the chest bone (with no chest bone, halfway between the legs and the
  shoulders). Hips: a box from the legs to the middle of the body; chest: a box in the chest bone's space, from the
  shoulders half the spine toward the chest bone, narrowed by the arms, so a chest bone turned against the hips keeps
  it between the shoulders and the chest; head: a sphere above the head bone; arms and legs: capsules along the bone's
  +Y, from the joint toward the next bone, a joint distance short. A chest bone forward or back of the line from the
  legs to the shoulders lengthens the spine and moves the middle of the body onto the legs-to-chest line, so its hips
  and chest boxes and chest joint differ from the builds before Quantum 3.1.1 (halfway between the legs and the
  shoulders) even when it is not turned, as in Unity; on a chest bone on that line, as on Godot's humanoid profile and
  the template, they are the same. Every limb has a body with its share of the
  total mass (Unity's fractions: hips 0.35, chest 0.15, head 0.08, each arm and forearm 0.025, each leg 0.10, each
  lower leg 0.06) and the drag as linear and angular drag.
- **Joints.** Every limb but the hips has a component list with one `PhysicsJoints3D` character joint to its parent
  limb (chest and legs to the hips, head and arms to the chest, forearms and lower legs to their upper limb), the
  entity reference `../../<parent>` from the prototype node (DEC-115), with Unity's anchors, axes and twist and swing
  limits. The chest joint's anchors are the middle of the body and the head joint's the head bone, each in its limb's
  space.
- **Root.** A root without a `QuantumEntityPrototype` child gets one, and a root without a `QuantumEntityView` (on
  itself or a child) gets one: nested member views bind through the root's view. Saving the scene gives the view its
  GUID and bakes the scene, the root as `Container` and the limbs as `Nested`.

The settings are Unity's `Reset` values (total mass 20, drag 1, head distance 0.1, chest and belly thickness 0.001,
no forward offsets), except three sizes for a humanoid in meters: limb thickness (capsule radius) 0.05 instead of 0.18,
joint distance 0.02 instead of 0.05 and head radius 0.12 instead of 0.4. Unity's sizes give a chest box of negative
width when the upper arms are less than 0.46 apart (Godot's humanoid profile has 0.2). Fit the shapes afterwards with
the gizmos or the inspector; a rebuild overwrites them.

**Bone direction.** Unity's builder has a bone direction setting, default +Y: the axis from a joint toward the next
bone. Godot's humanoid profile points every main bone's +Y at its child (checked by `RagdollBuilderSuite`), so a model
retargeted to it matches Unity's default, and the builder has no such setting.

**Axes.** Unity's joint axes and limits are copied component by component: Quantum's 3D axes are Godot's (DEC-055).
Godot's humanoid faces +Z with its left on +X, Unity's faces +Z with its right on +X, so the limits about X (the
bending of knees, legs, chest and head) act as in Unity, and the asymmetric twist limits about Y and Z (upper arms,
forearms) may act mirrored. Check the arms on the model and fit their limits in the inspector.

**Rebuild and undo.** "Build Ragdoll" is one undo action: it replaces the root's `RagdollLimbs` (undo puts the old one
back in its place, with its owners) and adds the root's prototype node and view when missing. Everything it adds is
owned by the root. A root that is no `Node3D`, a skeleton outside it or without hips is an editor error and changes
nothing.

**Threads.** Editor main thread. The builder reads the skeleton's rest poses and global transforms, so the root and the
skeleton are in the tree.

## How to test

```bash
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite RagdollBuilderSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumRagdollMenuSuite
```

`project/tests/Views/RagdollBuilderSuite` (headless game, editor build: it bakes its scene) builds on a skeleton with
every bone of `SkeletonProfileHumanoid` (`HumanoidTestSkeleton`) in a turned model: the profile's +Y points at each
child; the limbs, rest placements, offsets, shapes, masses, drag, joint limits, anchors and paths are Unity's; with the
chest bone turned against the hips and moved off the middle of the body and the legs-to-shoulders line, the chest box
lies between the shoulders and the chest bone and the chest and head joints' anchors meet in world space; with the
profile's unturned chest, the hips and chest boxes and those anchors are the ones the hips-space build gave before
Quantum 3.1.1; a skeleton without hips builds nothing. Baked and spawned with `PhysicsSystem3D`, every limb is a
member with a body and a collider, each joint connects to its parent limb's entity, the ragdoll falls in one piece
and every bone is on its limb node; so do the template's. `project/tests/Editor/QuantumRagdollMenuSuite` (headless
editor): the Scene dock submenu's item; a build on a bare root adds the container, a prototype node and a view, owned
by the root, as one undo action; a rebuild replaces the container; undo and redo restore each state; the template
written into `res://tests/Editor/` is named `RagdollEntity`, then numbered, never written over, baked into the
project's index (prototype and view GUIDs), with the skeleton, eleven limbs and a skinned mesh weighted to the limbs'
bones; the case removes its scenes and the index has its bytes from before. How the menus show in the docks is the
owner's editor session.
