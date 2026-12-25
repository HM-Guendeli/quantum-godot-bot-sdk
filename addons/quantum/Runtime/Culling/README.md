# Prediction areas (`Runtime/Culling/`)

Drag-and-drop nodes that say where the local player looks: entities inside the area stay in prediction, entities
outside it are culled from predicted frames and advance only with verified ticks (owner brief §3). The culling is
Quantum's own: the stock `CullingSystem2D` / `CullingSystem3D` and its single prediction sphere, set with
`QuantumGame.SetPredictionArea`. The addon ships no simulation code. Design: `docs/architecture/views-and-tools.md` (VT)
"Prediction culling" in the Quantum Godot repository. Game assembly, namespace `Quantum`.

| Type | Does |
|---|---|
| `PredictionArea3D` | `[GlobalClass] Node3D`, a sphere. Exports `Radius` (20 m). |
| `PredictionArea2D` | `[GlobalClass] Node2D`, a circle. Exports `Radius` (1000 px). |

## Usage

1. Keep Quantum's `CullingSystem3D` (or `CullingSystem2D`) in the game's `SystemsConfig`, first, so the systems after
   it skip what it culls (Quantum's default config and the template's configs do).
2. Add a `PredictionArea3D` or `PredictionArea2D` node, typically as a child of the local player's camera or
   character, so it follows by parenting, and set its radius in the inspector.

With no area in the tree, Quantum's default prediction area covers everything and nothing is culled.

## Setting the area

The areas add themselves to a static list (`InTree`) in `_EnterTree` and remove themselves in `_ExitTree`; they have
no `_Process`. Each runner sets the area itself, right before its `Service()`
(`QuantumRunner.SetPredictionAreaFromNodes`, called from the runner node's `_Process`): it merges every area into one
sphere (`TryGetPredictionArea`) and calls `SetPredictionArea` on its game. The last area to leave the tree restores
Quantum's default (`FPVector3.Zero`, `FP.UseableMax`) on the game of every runner under `QuantumRuntime`
(`QuantumRunner.ResetPredictionAreas`); with no area, the runner leaves the game's area as it is.

- The areas set none of their node properties. Their `ProcessPriority` is the one the inspector shows, Godot's 0 or
  the value saved in the scene, and changing it changes nothing for culling, because the runner reads the areas. Their
  scripts are not tool scripts, so in the editor they run no code and the inspector shows the node's own values.
- What counts is when an area moves. An area moved before the runner node processes, in `_PhysicsProcess` or in the
  `_Process` of a node with a priority below the runner node's 0, takes effect in the same frame; one moved later, for
  example under a camera that follows in its `_Process` at priority 0, takes effect in the next frame.
- Each area is a sphere at its global position; its radius (as a magnitude) scales with the largest global axis scale.
- Several areas are merged one at a time, each step the smallest sphere around the previous one and the next area:
  the smallest enclosing sphere for one or two areas, an enclosing one for more. Quantum culls with one sphere, so
  several areas far apart cull less than their union would; union culling waits for Quantum
  (`docs/upstream-reports/quantum-prediction-culling-callback.md`).
- 2D: the circle is converted with `GodotSpace` (y flipped, pixels per unit) and set with the `FPVector2` overload,
  on Quantum's x-z plane, where the stock 2D culling task reads it.
- Use one kind of area per game: 2D and 3D areas set the same prediction area; with both, the 3D areas set it.
- The conversion uses float math (`FP.FromFloat_UNSAFE`): culling never touches verified frames, so the sphere need not
  be deterministic. Setting the area allocates nothing.

## Invariants and threading

- Main thread only: the nodes, the list and `SetPredictionArea` run on Godot's main thread, right before `Service()`,
  which reads the area on the same thread.
- The list is one per process, so in a process with several games (one-process online tests) every game gets the same
  area.

## How to test

```bash
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <release zip> --suite PredictionCullingSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <release zip> --suite PredictionAreaEditorSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <release zip> --suite CullingEffectSuite   # online, QUANTUM_APP_ID
```

`PredictionCullingSuite` (local sessions, which have only verified frames, so it checks the area, not culling): the
game's prediction area equals the converted area and is set before `Service()` in the frame an area moved, at priority 0
or 5, for an area created in code and the 2D and 3D areas of a saved scene (`tests/Culling/PredictionAreas.tscn`),
which run with the scene's priority or Godot's 0; scale; several areas set the enclosing sphere on every running
game; an area inside does not grow it, one holding all others is the sphere; removed areas stop counting and the last
restores Quantum's default; the 2D conversion; with both kinds, the 3D areas set the area and, once they leave, the 2D
areas again; no allocation in 1000 updates. `PredictionAreaEditorSuite` (headless editor): a new area, created as the
Create Node dialog creates it, and the areas of that saved scene show in the editor the priority the game runs them
with. `CullingEffectSuite` (DEC-046): two clients with Photon's network simulation adding lag and the stock
`CullingSystem3D`; on predicted frames every entity outside the area is culled and none inside, verified frames are
never culled, no checksum error.
