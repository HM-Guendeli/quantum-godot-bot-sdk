# Entity views (`Runtime/Views/`)

Game developers see Quantum entities through Godot scenes. A scene with a `QuantumEntityView` node is a view; an
`EntityViewManager` in the game scene keeps one instance of the right view scene per entity with a `View` component,
binds the level's map entities to the views placed in the level, and the nested group members of an entity created from an entity prototype scene to the views
inside the root's instance. A de-bloated port of Unity's `QuantumEntityViewUpdater` and `QuantumEntityView` (DEC-010, DEC-034, DEC-047). Design:
`docs/architecture/views-and-tools.md` (VT), "Finding the game", "EntityViewManager", "QuantumEntityView and
listeners", "View registry: the view side", "Interpolation", in the Quantum Godot repository. Game assembly,
namespace `Quantum`.

| Type | Does |
|---|---|
| `EntityViewManager` | `[GlobalClass] Node`. Exports `Pooling` (off), `Provider` (a node implementing `IEntityViewProvider`) and `Culling` (`All`); `CullingFilter` (a `Func<Frame, EntityRef, bool>`, for `Custom`). `CulledSmoothTimeFactor` (4). `Game`, `SetGame(game)`, `GetView(entity)` (O(1)), `TeleportAll()`, signals `ViewSpawned(view)` and `ViewDespawned(view)`. Finds its game and its level, reconciles views with the frames, spawns and frees view scenes as its children, binds and hides map entity and nested member views, lets the level follow its toggleable statics, records the views' predicted ticks, computes the error decay factors. |
| `QuantumEntityView` | `[GlobalClass] Node`, the base class of view scripts. Exports `ViewGuid` (hint `quantum_guid`), `Target` (`".."`, a `Node2D` or `Node3D`), `Interpolate` (on), `SmoothTimeMode` (`Auto`), `SmoothTime` (0.05 s), `BindBehaviour`, `ManualDisposal`. `Game`, `EntityRef`, `PredictedFrame`, `VerifiedFrame`, `Manager`; `SubscribeEvent<T>`, `SubscribeCallback<T>`; virtual `OnActivate(Frame)`, `OnUpdateView()`, `OnDeactivate()`, `OnGameChanged()`. |
| `QuantumRagdollLimbView` | `[Tool, GlobalClass]` `QuantumEntityView` with an icon, the view of one ragdoll limb entity. Exports `Skeleton`, `Bone` (a dropdown of the skeleton's bones, as `BoneAttachment3D`), `BoneOffset` and the inspector button "Place Limbs at Bones"; its bone follows the limb ([Ragdolls](#ragdolls)). |
| `RagdollLimbModifier` | Internal `SkeletonModifier3D`, created as an internal child of a skeleton with limbs: writes their bones, parents first. |
| `IEntityViewProvider` | `Acquire(guid, scene)` and `Release(view)`: a game's own source of spawned views ([Pooling and providers](#pooling-and-providers)). |
| `IEntityViewListener` | The four calls, with the view, for other nodes of a view scene; the seam of the later GDScript bridge (DEC-025). |
| `EntityViewBindBehaviour` | `NonVerified` (default) or `Verified`: which frame creates and keeps the view. |
| `EntityViewSmoothTimeMode` | `Auto` (default) or `Custom`: where the smoothing time of a view's misprediction error comes from. |
| `EntityViewTransformHistory` | Internal: the manager's record of each moving view's previous predicted tick and of the corrected version of the tick it showed ([Interpolation](#interpolation)). |
| `EntityViewTransformData` | Internal struct: one tick of an entity's `Transform3D` or `Transform2D` in the history. |
| `EntityViewUpdateParameter` | Internal struct: what the manager computes once per view update for the views' transform updates. |
| `EntityViewCulling` | `All` (default), `Predicted` or `Custom`: which entities get a view at all ([Culling](#culling)). |


## Usage

```csharp
public partial class ShipView : QuantumEntityView {
  protected override void OnActivate(Frame frame) {
    SubscribeEvent((EventShipHit e) => { if (e.Ship == EntityRef) Flash(); });   // removed on deactivation
  }

  protected override void OnUpdateView() {
    if (PredictedFrame.TryGet(EntityRef, out Health health)) { ... }            // visuals: predicted frame
  }
}
```

A scene `Ship.tscn`: a `Node3D` root with the visuals, a child `QuantumEntityView` node with `ShipView.cs`, and any
nodes implementing `IEntityViewListener`. Saving the scene in the editor gives the view its `ViewGuid` and bakes the
scene into the asset index (`Editor/Baking/README.md`); an entity whose `View.Current` names that GUID gets an
instance. The view is the scene root or a direct child of it. A view script needs no `[Tool]`: the editor plugin, not
the view, assigns the GUID. `EntityViewManager` goes once into the game scene; connect its signals for spawn and
despawn notifications.

A level's entity nodes (a node with a `QuantumEntityPrototype` child) and an entity prototype scene's nested members take a view the same
way, as a `QuantumEntityView` child of the entity node; they need no `ViewGuid`. The level must be in the tree while
the game plays its map (`Editor/Baking/README.md` for what the bake records).

## The manager

**Finding the game** (`EVU:203`, `EVU:313-347`). In `_EnterTree` the manager subscribes to the global callbacks and,
without a game, takes `QuantumRunner.Default.Game` (a scene loaded while a session runs). Otherwise it observes the
first game that raises `CallbackGameInit`. `SetGame` switches games: the views stay bound to their entities, get
`OnGameChanged`, and the next update keeps those the new game has. `CallbackGameDestroyed` and `_ExitTree` deactivate
and free every view at once and forget the game; leaving the tree also unsubscribes.

**The sync pass** runs on `CallbackUpdateView` of its game (`EVU:414-483`): over the verified frame for views bound to
verified data, then over the predicted frame for the others (`EVU:430-433`). Each pass first walks the entities with a
`View` (`EVU:584-621`):

- no view yet: create one if the registry entry's bind behaviour is this pass's;
- `View.Current` changed: destroy the view and create the new one (the bind behaviour is the new entry's);
- `View.Current` revoked (invalid) or not in the registry: destroy at once, before the events; a bound view (map entity
  or nested member) is not the `View`'s to revoke and stays;
- otherwise mark it seen, and the views of its entity group's members with it (a member without one is bound,
  [below](#map-entities-and-nested-members)).

A new entity whose entry lists nested paths but which owns no `EntityGroup` (a member whose `View` names its root's
view, as Unity's older bakes gave it) is decided after the walk: if its root bound it meanwhile, nothing is spawned,
so the member never gets an instance of its own in either iteration order. Then the pass binds the map entities
([Map entities](#map-entities-and-nested-members)).

Each view update has a generation number; a view stamped with an older one was not seen and is destroyed on
`CallbackUpdateViewAfterEvents`, so event handlers of this update still find it with `GetView`. Every seen view then
gets `OnUpdateView`; a nested member right after its root, whose target is the member's parent space. Unity's `FindAsset` per entity and its prefab load to read the bind behaviour are replaced by the
GUID and the registry entry (R004 F5, DEC-036).

**Lookup.** The registry is `Game.ResourceManager` when that is a `QuantumAssetDB`, otherwise
`QuantumAssetDB.Global` (a replay's asset copy has no views), resolved at the first lookup. Per GUID the manager keeps
the `PackedScene` (loaded with `ResourceLoader` the first time the GUID appears) and the registry entry (root path,
nested paths, bind behaviour) while it observes the game. The manager owns its scenes, as `QuantumAssetDB` owns its
assets (DEC-086): it loads them past Godot's resource cache (`CacheMode.Ignore`; their dependencies, such as meshes and
textures, still come from the cache) and disposes them when it forgets them (`SetGame`, release, a scene without its
view). A scene loaded through the cache and dropped would stay there with only its C# wrapper, and the next manager's
load of it (a level restart) crashes once the GC collected the wrapper (X008, S002). The cost is one parse of the scene
file per manager and view scene, also when game code holds the scene in the cache, and the scene's own sub-resources
(a material defined in the scene file) are the manager's copies, not those of a cached load of the scene. What the
scene depends on (resource files, instanced scenes) still goes through the cache; a C# resource among them ends
through the GC once the views are freed, which leaves a level restart exposed to the same crash (known-issue entry,
DEC-134; measured by `ViewSceneDependencySuite`). A GUID the registry does not list, a scene that does not load and a scene
without a `QuantumEntityView` at the registered path are each logged once (`Log.Error`) and give no view. Nothing is
loaded from a path in simulation data.

**Spawn** (`EVU:661-772`): instantiate (or take a pooled or provided instance, [below](#pooling-and-providers)), add the instance as the manager's child (its `_Ready` runs and finds the
listeners), bind `EntityRef`, `Game` and `Manager`, snap the target to the entity's pose in the predicted frame
([Interpolation](#interpolation)), call `OnActivate(frame)` with the frame the entity was found in, emit
`ViewSpawned`, then bind the entity's group members ([below](#map-entities-and-nested-members)). **Destroy**
(`EVU:774-818`): a root first releases its bound members, then `OnDeactivate`, `ViewDespawned`, and the instance leaves
the tree at once and is freed at the end of the frame, pooled, or handed to the provider. A bound view is hidden instead (`Visible = false` on its
`Node3D` or `CanvasItem` target). A `ManualDisposal` view is only forgotten: it keeps `Game` and `EntityRef`, stays in
the tree (and visible) and frees itself. A view that game code freed is forgotten without calls, and created again
while its entity exists.

### Culling

A port of Unity's `IQuantumEntityViewCulling` on `QuantumEntityViewUpdater.Culling` (`EVU:529-572`): it decides which
entities get a view at all; the simulation is used as is. `Culling` is an enum, not an interface: `All` (default),
`Predicted` (only entities the predicted frame keeps: in the predicted frame's pass, for `NonVerified` views, an entity
`IsCulled` says so is left out; verified-bound views are not culled, as in the manual's sample, which reuses
prediction culling for non-verified views only) and `Custom` (`CullingFilter(frame, entity)` with the pass's
frame says whether the entity gets one; no filter is `All`). Both walks of a pass (`View` and `MapEntityLink`) test
each entity first; a left-out entity is skipped before any lookup, so it is never instantiated or bound, and its view,
if it had one, is not marked seen and goes after the events like any unseen view (pooled with `Pooling`; a map entity
view is hidden). Group members follow their root, as in Unity (`MarkSeen`). The filter is game code: the walk stops when
it released the manager or switched games (DEC-097).

Unity's cost, reviewed for this port: the culler returns an `IEnumerable` per pass and kind (dynamic, map), so each
view update makes up to four interface enumerations, each boxing a `List<T>.Enumerator` or allocating a `yield`
iterator, and the manual's sample copies every kept `(EntityRef, View)` into a list first; the kept entities then go
into the `_activeEntities` hash set, and every active view is looked up in it to find the dropped ones. Here the test is
inline in the existing walk: `All` costs one hoisted `bool` per walk, the other modes one bit test
(`Predicted`) or one delegate call (`Custom`) per entity, no copy, no allocation, and dropped views are found by the
generation stamp as before.

Measured online by P003 (`ViewCullingBenchmark`; numbers in `docs/architecture/views-and-tools.md`, Open point 5):
`Predicted` cuts the view update to about a seventh with 10 % of the entities in the prediction area, but while the
predicted frame is the verified one (no prediction, common at low ping and high frame rates) nothing is culled, so
every entity gets its view back for that update and loses it again in the next.

### Pooling and providers

Unity's `QuantumEntityViewPool` and `IQuantumEntityViewPool` (`EVU:873-904`), reduced to a switch and two calls
(DEC-034, R004 F7). With `Pooling` on, a destroyed spawned view's instance, detached from the tree, is pushed onto the
stack of its view GUID (`ViewAsset`); the next spawn of that GUID pops it (skipping views game code freed) before it
instantiates. A detached node costs nothing in traversal, physics or rendering. The pool only receives released live
views, so it holds at most the peak live count per GUID. It is freed by the release (game destroyed, tree exit), whose
own despawns free rather than pool, as no game is observed then. `ManualDisposal` views and views game code freed or
moved elsewhere are never pooled. Reuse needs no reset of its own: activation rebinds every field, re-resolves the
target, shows the newest tick and drops the error and the remembered teleport frames, and deactivation removed the
subscriptions; the root keeps its `Members` array, whose
views were unbound with it and are bound again by `MarkSeen`; ragdoll limbs register again in `OnActivate`. `_Ready`
does not run again; `_EnterTree` and `_ExitTree` do.

With `Provider` set to a node implementing `IEntityViewProvider`, every spawn calls `Acquire(guid, scene)` (`null`: no
view this update) and every destroy `Release(view)` after removing the instance from the manager; the manager never
pools or frees those views. The instance root is the view's `Owner`, or the view when it is the scene root. A
`Provider` node without the interface is logged on `_EnterTree`, and the manager makes its views itself.

### Map entities and nested members

These views are **bound**, not spawned: they are already in the tree, the manager never instantiates or frees them,
and they write their target's **global** transform ([Interpolation](#interpolation)). Otherwise they are views like
the others: `GetView`, the lifecycle, listeners, signals, teleports, `TeleportAll`, exception isolation, the release.

**The level** (`EVU:549-558`). In a pass whose frame has `MapEntityLink`s, the manager uses a held level while it is
in the tree for the frame's map or a dynamic map's source map; otherwise `QuantumMap.Find` for the map, then for the
source map. It holds the last two levels it found (`MapEntityLevel`), so during a map change, while the verified frame
plays the old map and the predicted frame the new one, neither level is found again in every pass. On a new level it
reads the map entity view paths once (`QuantumAssetDB.GetMapEntityViews`, which allocates) and resolves them relative
to the `QuantumMap` node. After that update's passes, the level's views that no entity bound are hidden, as Unity
disables orphaned map entity views (`EVU:436-450`). Without a level the map entities get no view; their bound views
are not seen and released after the events. A missing level is an error only for a map the verified frame plays: a
predicted map change may still roll back, and its level comes once the change is verified, so until then nothing is
bound or logged (Unity skips both silently). For a game a `QuantumMapLoader` observes (`Runtime/README.md`, "Map
loader"), the loader loads the verified frame's level and reports a missing one, so the manager logs nothing for its
maps, also while a load runs.

**Toggleable statics** (DEC-148, no Unity counterpart). After the predicted pass, when the asset index links statics to
the predicted frame's map (`QuantumAssetDB.GetStaticLinks`, no allocation), the manager finds that map's level as above
and calls `QuantumMap.UpdateStatics` with the predicted frame: the level shows and hides each marker's visual and the
marker emits `EnabledChanged` on a change (`Runtime/Authoring/README.md`). A dynamic map has its own GUID and no links,
so its level's statics are left as they are. A game code change of the manager from a marker's signal ends the update.

**Map entities** (`EVU:711-752`), in each pass after the `View` walk: an entity with `MapEntityLink` whose view is
bound is marked seen; one whose view was spawned from a `View` component is the `View` walk's. Otherwise the view at
`Index`, if its `BindBehaviour` is the pass's, is bound: a view still bound to another entity (a restarted map) is
released first; then the target is shown, the view activated (snapped) and `ViewSpawned` emitted. On removal the view
gets `OnDeactivate`, `ViewDespawned` and a hidden target; binding again shows it.

**Nested members** (`EVU:672-702`). When a view scene's entry lists nested paths, each new instance resolves them
(`Members`, index-aligned with `EntityPrototype.Nested`). Whenever the root is marked seen, first right after its
`ViewSpawned`, each member that `frame.GetEntityGroupIterator(root)` yields, with its index, is marked seen with it;
one without a view binds to the view at that index: the target is shown, and the view gets the root's GUID, bind
behaviour and the pass's frame. A member that already has a view keeps it; a nested view still bound to another entity
waits until it is released. A member whose entity went away while the root lives is deactivated and hidden after the
events; when a rollback brings the entity back (a misprediction removed it), the root binds it again in the first
update that has it (Unity never does). When the root goes, its still-bound members get `OnDeactivate` and
`ViewDespawned` first and go with the instance.

**Errors**, each logged once (`Log.Error`), the entity getting no view: a map entity view path that is not a
`QuantumEntityView` (once per level found), a `MapEntityLink.Index` outside the level's views (once per level), no
`QuantumMap` for a map the verified frame plays (once per map; also for a map that has only toggleable statics), a nested path that does not reach a view (once per
view GUID: the path is dropped from the cached entry).

**Game code that changes the manager** while it walks its views (Unity has the same gap): a view or a signal handler
may call `SetGame`, remove or free the manager, or free views. Every walk that calls game code iterates a list it owns
by index and stops as soon as the manager was released or switched games (a version number that `SetGame` and the
release bump); the next update starts over. The per-update walk collects the seen views into a reused list first,
then updates them, skipping views freed during the walk. The release forgets the game and every view before it
despawns the first one, so each view is despawned once and a handler that switches games or removes the manager finds
it empty; the release and `SetGame` copy the views into a new list, as these are rare.

Dropped from Unity (VT, DEC-034): view contexts, scene view components, the culling filter hook, node renaming, gizmos,
`LateUpdate`, the verified half of the transform history and the snapshot timer, the error correction rates and teleport
distances of the `Prediction` mode, the parent transform option, prewarm counts, the interpolation modes other than
exponential decay, the screen-change teleport.

## The view

The lifecycle (`EV:557-759`): `OnActivate(frame)`, `OnUpdateView()` on every view update, `OnDeactivate()`, and
`OnGameChanged()`. Listeners get each call after the view, except `OnDeactivate`, which they get before it, as Unity's
view components. Godot's `_Ready` replaces Unity's `OnInitialize`; `Game` and `EntityRef` are set only from
`OnActivate` on. Code that must run after all views, such as a camera, uses a `ProcessPriority` higher than the
runner node's instead of `LateUpdate` (R004 F7).

**Listeners** are found once per instance in `_Ready`: the nodes of the view's entity that implement
`IEntityViewListener`, in tree order: the view's parent (the entity node; for a view that is a direct child of its
scene's root, that root) and its descendants, or the view and its descendants when it is a scene root or the entity
node itself (it has the `QuantumEntityPrototype` child; in an exported game, whose scenes have no prototype nodes, the
export's metadata `quantum_entity_node` instead, so the scope is the same as in editor play). The
walk does not descend into another `QuantumEntityView`, nor into a node that has one as a direct child (another
entity's node in a level or an entity prototype scene), unless it is an ancestor of this view. So a map entity's view gets the
listeners of its entity node, not of the whole level, and a root entity's view does not get its members'. A derived
`_Ready` should call `base._Ready()`; if it does not, the first activation finds them.

**Subscriptions.** `SubscribeEvent<T>` and `SubscribeCallback<T>` subscribe through `QuantumEvent` and
`QuantumCallback` with the view as listener ("only while processing", DEC-069) and a filter on the view's current
game. Deactivation removes every one of them, also for a `ManualDisposal` view that stays alive; calling either on an
unbound view throws `InvalidOperationException`.

**Exceptions.** Each call of the view and of each listener runs in its own `try`/`catch`. The exception is logged with
`Log.Exception`, once; the first line names the view's path, the entity, the listener's path from the view and the
call (`QuantumEntityView <path> (<entity>): [listener <path>.]<call> threw an exception; the other views go on.`). The
other listeners and views go on, so a broken view script never stops `Service()` and the session.

## Interpolation

Every view with `Interpolate` on moves its `Target` as Unity 3.1's `ExponentialDecay` mode does since `c2dee6d5`
(the decision that supersedes DEC-035's "no frame history, no sub-tick target, no error buffer"; R004 F3, option B): it
shows the entity's pose between the last two predicted ticks, plus the misprediction error, which decays
exponentially. Also a view bound to verified data reads the predicted frame. The target's current pose is never read.

- **History.** The manager keeps an `EntityViewTransformHistory`, the predicted half of Unity's
  `QuantumEntityViewTransformHistory` (no verified half: there is no snapshot interpolation). For each view that moves
  a target it records two entries from the observed game's frame callbacks: the tick the newest predicted tick
  advanced from (`CallbackCopyPreviousPredicted`, once per session update, before the last predicted tick), and the
  latest version of the tick the previous update showed, re-simulated or verified (`CallbackCopyPreviousUpdatePredicted`).
  An entry holds the entity's `Transform3D` or `Transform2D` (`EntityViewTransformData`) and the tick it came from; a
  view reads only the tick it asks for. Unity keeps four previous ticks per view; one is enough, as one is written per
  update and read until the next. A view registers in the manager's view update while it moves a target (so
  `Interpolate` may change at run time) and leaves on despawn; the arrays grow by doubling and are never shrunk, so
  recording allocates nothing. A game switch and `CallbackGameResynced` drop the recorded ticks.
- **Pose.** Position `lerp(previous tick, newest tick, Game.InterpolationFactor)`, rotation `slerp` (3D, unit
  quaternions; a zero rotation shows as the identity) or the shortest angle (2D, `Mathf.LerpAngle`). Without the
  previous tick (spawn, just registered, after a game switch) the newest tick as it is. Poses go through `GodotSpace`
  (`Runtime/README.md`, "Coordinates"). At a constant speed the view moves at that speed on the session's clock, with
  no ripple per tick.
- **Error.** Each update compares the tick the view showed last, as it showed it, with that tick's corrected version
  from the history: the difference (position, and the rotation that turns the corrected rotation into the shown one,
  or the angle in 2D) is added to the view's error once, so the view keeps showing where it was. The error is added to
  the pose and then reduced: `error *= 1 − α`, the rotation slerped to the identity by `α`. A correct prediction
  (equal fixed-point values) adds nothing. Only a session that predicts books errors (`Session.IsPredicted`; not in
  lockstep). Unity applies its rotation error `inverse(corrected) × shown` on the left of the pose, which gives back the
  shown rotation only when the two rotations commute; the port books `shown × inverse(corrected)`, which always does.
- **Smoothing time.** `α = 1 − exp(−Δt / τ)`. Each view picks its `τ` with `SmoothTimeMode`, a port of Unity's
  `OverrideSmoothTime` and `SmoothTime` (`EV:1029-1034`). `Auto` (default): `τ` = one tick, `1f / UpdateFPS` (the
  simulation delta time), for a predicted entity, and `CulledSmoothTimeFactor` (4) ticks while
  `Frames.Predicted.IsCulled(entity)`, as a culled entity advances only when verified ticks arrive, in bursts (Unity:
  3 ticks, `EVU:457-460`). `Custom`: `τ` = `SmoothTime` (seconds, default 0.05) for both; 0 corrects at once. The
  manager computes the two `Auto` factors once per update; a `Custom` view computes its own. `τ` only sets how fast a
  misprediction is corrected; it does not delay the view.
- **Clock** (DEC-093). `Δt` is the manager's `GetProcessDeltaTime()` when the observed runner's `DeltaTimeType` is
  `EngineDeltaTime` (scaled by `Engine.TimeScale`, as the simulation is), otherwise the real time since the previous
  view update (`Time.GetTicksUsec`), as `Default` and the unscaled modes advance the simulation in real time. The
  runner is found once per game (`QuantumRunner.FindRunner`). Unity always uses unscaled time.
- **Targets.** `Target` is resolved on activation: a `Transform3D` drives a `Node3D` and a `Transform2D` a `Node2D`. A
  spawned view writes their local `Position` and `Quaternion` (scale kept) or `Rotation`. Under the manager, a plain
  `Node`, that is the scene's root space: Godot's transform chain stops at a plain `Node`, in 3D and in 2D, wherever
  the manager sits (VT open point 1, tested). A bound view (map entity, nested member) stays where the level or the
  root's instance put it and writes the global pose: `GlobalTransform` with the global scale kept (3D),
  `GlobalPosition` and `GlobalRotation` (2D). A script that moves the target is overwritten on the next update, and a
  member dragged by its moving root is put back on its own pose at once. An entity whose transform the target cannot
  show is logged once on activation and the target is left alone. A 2D simulation drives `Node2D` views only
  (DEC-061).
- **Teleports.** Position and rotation snap separately, without interpolation and dropping their error, as Unity's
  `DetectTeleports` (`6d8dc2f9`): when `PositionTeleportFrame` or `RotationTeleportFrame` is the shown predicted tick,
  so every update that shows that tick snaps instead of interpolating from the tick before the teleport, or when it
  changed since the previous update: a teleport in an earlier tick simulated since then (also the first of two ticks of
  one frame), or a rollback that adds a teleport before the shown tick, for late input or a culled entity, or undoes
  one, snaps instead of sliding. Activation (before `OnActivate`) shows the newest tick as it is; the update after
  `TeleportAll()` does too, for every view once, without interpolation and dropping the error. Activation, a game
  switch and `TeleportAll()` drop the error and the remembered teleport frames.
- **`Interpolate` off.** The target is never written, not even on activation; the script moves it in `OnUpdateView`
  (DEC-010). Set it in the view scene. Turned on later, the view shows the newest tick on its next update and
  interpolates from the update after.
- **Physics interpolation** (VT open point 3). Views move in `Service()`, in `_Process`; with the project's physics
  interpolation on, Godot would show such a node up to two physics ticks late (measured headless: a node moved every
  frame was rendered one to four frames' movement behind). Activation therefore sets the target's
  `PhysicsInterpolationMode` to `Off` while `Interpolate` is on; its children inherit it.

The order per view is Unity's: transform first, then `OnUpdateView` and the listeners, so a script reads the moved
target.

## Ragdolls

A ragdoll is an entity prototype scene: the root entity node with a view and the model (a `Skeleton3D` with its skinned meshes), and
one nested entity node per limb with a `QuantumEntityPrototype` (collider, body, a `CharacterJoint3D` in
`PhysicsJoints3D` to its parent limb) and a `QuantumRagdollLimbView` instead of a plain view. The simulation needs no
code of ours; the limb views make the skeleton follow the limbs, the counterpart of Unity's `QuantumRagdollLimbView`
and `QuantumRagdoll.LateUpdate` (hips in local space, no `Root`).

- **Building.** Right-click a humanoid `Skeleton3D` in the Scene dock, "Quantum → Build Ragdoll": the limb nodes,
  their prototypes (shapes, bodies, joints) and views are generated as Unity's `QuantumRagdoll` builds them, in one undo
  step (`Editor/Ragdolls/README.md`). "Create New → Quantum Scene → 3D → Ragdoll Entity" in the FileSystem dock writes a
  ready template. The rest of this list is what the builder sets up, for a ragdoll made by hand.
- **Authoring.** Set `Skeleton` and `Bone` (the bone's name, picked from the skeleton's bones) on each limb view, then press "Place Limbs at Bones" on
  any of them: every limb node of the edited scene on that skeleton moves to its bone's global rest pose (rotation and
  origin; its scale stays) and its view stores `BoneOffset`, the bone's pose in the limb node's space (the skeleton's
  scale ends up there). One undo step. The bake then reads each limb entity's transform at its bone's rest pose. Fit
  the colliders with their shape offsets, not by moving the limb nodes, and press the button again after changing the
  skeleton. Keep the limb nodes siblings under the scene root or under a node that does not move (the builder's
  `RagdollLimbs`), not under each other or under the skeleton: each bound view writes its own node's global pose, so a
  limb node under another moving node is carried by it until its own view writes it again.
- **Runtime.** A limb view is a nested member view: bound by index through the root's view, interpolated, culled,
  snapped on teleports and rolled back like any other ([Interpolation](#interpolation)); its target is the limb node.
  On activation it finds `Bone` and registers with the skeleton's `RagdollLimbModifier` (created on the first limb);
  on deactivation it unregisters and the bone gets its animated pose back. A missing skeleton or limb node or an
  unknown bone is logged on activation (`QuantumRagdollLimbView <path>: <problem>; the limb drives no bone.`) and the
  limb drives nothing. A derived script that overrides `OnActivate` or `OnDeactivate` calls the base method.
- **The modifier.** In the skeleton's update it sets each registered bone's skeleton-space pose to the inverse of the
  skeleton's global transform × the limb node's global transform × `BoneOffset` (`SetBoneGlobalPose`), sorted by
  bone depth, so a parent is written before its children and never moves a placed child. Bones without a limb keep
  their local, animated pose and follow their parent. The skeleton runs its modifiers after the animation and after
  every `_Process` of the frame (with the default `ModifierCallbackModeProcess` Idle), so the bones show the views'
  poses of the same frame, before drawing; Godot restores the unmodified poses after the update, so the modified pose
  is seen in the skin and in `skeleton_updated`, not through `GetBonePose` later. A frame allocates nothing.

## Threading

Main thread only. Every lifecycle call, spawn, scene load and destroy runs inside `Service()`, in the game's
`CallbackUpdateView`, `CallbackUpdateViewAfterEvents` and `CallbackGameDestroyed`; `_EnterTree`, `_ExitTree` and
`SetGame` run on Godot's main thread. The frames are valid during these calls and are never kept. The view update
callbacks are subscribed "only while processing" (DEC-069): a manager that cannot process, for example in a paused
tree, skips view updates until it can again; `ProcessMode.Always` keeps the views in sync while paused. Game init and
destroyed reach it regardless.

## Invariants

- At most one active view per entity; `GetView` returns it until it is destroyed.
- A view of an entity that left the frame is destroyed after the events of that update, never before; a revoked view
  is destroyed before them.
- Spawned views are children of the manager; a destroyed view leaves the tree at once and is never called again until
  a pool or provider gives it to a new entity, when it is activated as a new view.
- The pool holds only detached instances of released views, at most the peak live count per GUID, and is empty once
  the manager is released.
- The manager never instantiates or frees a bound view (map entity, nested member); it shows its target when it binds
  it and hides it when it releases it. A nested member is bound only while its root's instance is.
- A group member never gets an instance of its own while its root's instance binds it, in any iteration order.
- An entity `Culling` leaves out has no view: it is never instantiated or bound, and its view goes after the events.
- Once the views exist, a view update allocates no managed memory (no new GUIDs, no spawns, no new level), transforms,
  bound views and every `Culling` mode included (with a filter that allocates nothing): the generation stamp replaces Unity's hash sets, the unseen and update lists are reused,
  the listeners and members are arrays, the level's views are resolved once, the `Auto` factors are computed once per update,
  the targets once per activation, and the transform history records into arrays that only grow.
- A view moves only its own target, only while `Interpolate` is on, and only to the predicted ticks' poses plus its
  misprediction error; it never reads the target's pose.
- Signals fire at spawn rate only, one `ViewSpawned` per spawn and one `ViewDespawned` per destroy (DEC-027).
- No view scene the manager loads is in Godot's resource cache, and the manager disposes each one when it forgets it.
- Simulation data reaches the view layer only as GUIDs, answered from the registry (DEC-036); a GUID that names no
  view is a failed cache entry, logged once.
- Nothing in the addon uses `unsafe`; games get `AllowUnsafeBlocks` from `Build/Quantum.Godot.targets` for Quantum's
  pointer-based component access in view code.

## How to test

```bash
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip>
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite EntityViewManagerSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite EntityViewPoolingSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite EntityViewCullingSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite ViewSceneDependencySuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumEntityViewSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite ViewInterpolationSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite StaticColliderVisualSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite RagdollLimbViewSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite InterpolationTestSceneSuite
```

`StaticColliderVisualSuite` (toggleable statics' visuals and signals with a baked level) is described in
`Runtime/Authoring/README.md`, `InterpolationTestSceneSuite` (the interpolation test scene played on its own bake: an
interpolated map entity view and a listener showing the tick pose) in `project/tests/Views/InterpolationTest/README.md`.

`project/tests/Views/`: `EntityViewManagerSuite` (spawn on create; recreate on a GUID change; a revoked `View`
destroyed before an event handler runs; a removed entity's view found by an event handler and destroyed after the
events; a `Verified` bind spawning only once verified; an unknown GUID and a scene without a view logged once, no view;
a destroyed game freeing all views; a manager leaving the tree releasing its views and binding again on return, and
leaving no view scene in the cache (under a `FinalizerGate`); a
late manager binding the running game; `SetGame` and `OnGameChanged`;
`ManualDisposal`; one signal per spawn and despawn; the manager removed from a view's `OnUpdateView`, `SetGame` in a
`ViewDespawned` handler of the destroy walk and of the release, each without an exception reaching the session; no
allocation in 120 view updates of 50 3D and 50 2D views; with baked scenes: map entities bound, not spawned, with the
listener of their entity node only; a map entity whose view is its own entity node getting the listeners under the
view only, in the source level and in its copy customized by the export plugin; a removed map entity's view hidden and
a restarted map rebound; orphaned views hidden; map entity views hidden, not freed, on tree exit and a destroyed game; the map errors and the nested error
logged once; a level added later; a predicted map change binding nothing and logging nothing until its level is added,
allocating nothing while the two frames play the two levels; a map change whose level never comes logged once, when
the verified frame plays it; nested members bound by index with their own listeners, following their entities,
hidden when gone while the root lives, bound again when a rollback brings a member back, released with the root; no
own instance for a member whose `View` names the
root's view, before and after the root in the iterator and in entity index; no allocation in 120 updates of bound
views), `EntityViewPoolingSuite` (a pooled view detached, kept and reused for the next entity of its GUID, activated
again and snapped to the new pose, one signal per use; a pool of three serving three of four spawns; the pool freed
with the game and with the manager; a provider (`KeepingViewProvider`) asked for every spawn and handed every despawn,
its views never freed; a provider node without the interface logged; with baked scenes: a reused Squad root binding
its new members and showing a member hidden before), `EntityViewCullingSuite` (culled through `CullingTestSystem`: `All`
keeping culled entities' views; `Predicted` giving culled entities no view and leaving a verified-bound one its view, removing a view
after the events once its entity is culled and creating it again once it is not, freed, or reused from the pool with
`Pooling`; `Custom` asking the filter for each entity with the pass's frame and following its answer both ways, every
entity without a filter; no allocation in 120 updates of 100 entities, half left out, for `Predicted` and `Custom`;
with baked scenes: a culled map entity's view released and hidden, then bound again, and the filter holding back and
releasing a map entity), `ViewInterpolationSuite` (spawn snaps in 3D and 2D; 2D y
flip and scale; a 2D entity moved by `InterpolationTestSystem` at a constant speed shown between its last two ticks at
`InterpolationFactor` in every update, at that speed on the session's clock, no ripple per tick; a 3D entity's position
lerped and rotation slerped between its last two ticks; a misprediction, shown from a changed copy of the predicted frame
(`HeldPredictedFrame`) and corrected by recording the real frame, decaying by `(1 − α)^n` in position and rotation for
a predicted and a culled entity with `Auto` and a `Custom` one in 3D and in 2D; a teleport and `TeleportAll` dropping
the error; a teleport a rollback adds before the shown tick snapping without the error, and its undo snapping back;
the manager booking the error and decaying it by `1 − exp(−Δt / τ)` with `Δt` = `GetProcessDeltaTime()` for `Auto` (1
and 4 ticks) and `Custom` (50 ms), keeping it at time scale 0 for `EngineDeltaTime` and decaying it in an unscaled
mode; a teleport in the first of several ticks of one frame; a teleport snapping in every update that shows its tick,
at any interpolation factor; `TeleportAll` once, over a script's write, then
interpolating again; `Interpolate` off; local equals global under a moved `Node3D` and `Node2D`; targets not
physics-interpolated; a mismatched target logged; with baked scenes: map entity views under a moved, turned parent
showing their pose globally with their scale kept, snapping on a teleport, a move shown between the last two ticks on
the global path, and a misprediction decaying in global space; 3D and 2D nested members showing their own pose
globally after their turned root moved in the same update, and a 2D member's misprediction decaying in global space),
`RagdollLimbViewSuite` (editor builds; `Bone` a dropdown of the skeleton's bone names once `Skeleton` is set; a ragdoll
scene built in code and baked with `BakedViewScenes.EntityPrototypeSceneSession`: a
turned, scaled `Skeleton3D` with a skinned mesh, Hips → Spine → Head and Hips → Leg, limb nodes Spine, Hips and Leg in
that tree order; "Place Limbs at Bones" placing misplaced and nested limb nodes at the rest poses with their offsets;
spawned bones at rest; a teleport of two limbs shown in the `skeleton_updated` of the same frame, parent first (read
through `SkeletonPoseProbe`); an interpolated move keeping the bone on its limb node every update and settling on the entity;
the unmapped Head following Spine; an unbound limb handing its bone back to the animated pose; a pooled ragdoll reused
for the next ragdoll driving its bones from the new limbs),
`QuantumEntityViewSuite` (lifecycle order with two listeners; subscriptions filtered to the view's game and removed on
deactivation; an exception in a view and in a listener logged with `ExpectError` while every view keeps updating) and
`ViewSceneDependencySuite` (a Godot behaviour pinned, DEC-134: once a released manager's views are freed, the C#
resource of a scene its view scene instances stays cached with a collected wrapper until its finalizer has run, under a
`FinalizerGate` with nothing loaded; it fails once Godot frees it with the scene).

The sessions are local (`ViewTestSession`): the resource manager is a `QuantumAssetDB` built from an index the test
writes, with a `SimulationConfig` and a `SystemsConfig` as `.tres` files in `user://tests/views/` and six view entries
for the scenes `ProbeView3D.tscn`, `ProbeView2D.tscn`, `ManualProbeView3D.tscn` (`Interpolate` off),
`ProbeView3DWithPart.tscn` (instances `ProbePart.tscn`, whose embedded `ProbePartData` is a C# resource) and
`NoViewScene.tscn`. `ViewTestSystem` (test code) runs the frame actions a case queues inside a tick of its game;
`CullingTestSystem` culls the entities a case lists in every tick (`FrameBase.Cull`), the stand-in for prediction
culling until M3; the event `ViewProbe` is the development project's fixture
`QuantumUser/Simulation/ViewFixtures/`. A session can list other systems instead: the online view culling benchmark
(`ViewCullingBenchmark`, P003) lists Quantum's `CullingSystem3D` and `ViewCullingBenchSystem`, and runs on the
session's `Assets` and `RuntimeConfig`. A local session's verified frame is never behind its predicted one, so
`FrozenVerifiedFrame` holds a copy of it in `Frames.Verified` before the manager's handler runs; a local session never
rolls back, so `HeldPredictedFrame` puts a copy of an earlier predicted frame in `Frames.Predicted`, as the frame a
rollback simulates again.

The baked cases (editor builds, `#if TOOLS`) use `BakedViewScenes`: a 3D level with three map entity views and one map
entity without a view, a 3D Squad entity prototype scene (members `A`, `B` with views, `C` without) and a 2D Pair one, built in code,
saved into `user://tests/scene-baker/` and baked by `QuantumSceneBaker` at test time with a `SimulationConfig` and a
`SystemsConfig` (`EntityPrototypeSystem`, `ViewTestSystem`, `CullingTestSystem`); `ViewTestSession` then runs on the
bake's index with the level as the map. A case may edit the index before the database reads it, to break a path. The
map change cases bake the level and the self-view level together (`MapChangeSession`) and switch the map in a tick.
