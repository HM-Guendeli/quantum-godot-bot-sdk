# The template game (`Template/`)

A small local game in a 2D and a 3D level, the starting point a new Quantum Godot game gets from the addon's game
template (`addons/quantum/Templates/Game/`, copied into the game by its first build). Two players on one keyboard
each move a character inside the walls of the level; two teleport pads send a character from one to the other; coins
appear at random places and vanish when a character reaches them or after five seconds. It shows the whole local loop
and each feature of a Quantum level built in Godot once: gameplay in `.qtn` and systems, its assets as `.tres` files,
view scenes in C#, a level that is a Quantum map with static colliders and map entities, an entity prototype scene, and a level
that starts a session, feeds it input and shows its entities. Each level can also start online for testing
([Play it online](#play-it-online)).

## What the copy brings

| Path in the game | Content |
|---|---|
| `Quantum.Dotnet/` | the gameplay project and the tests project (hidden from Godot by `.gdignore`) |
| `QuantumUser/Simulation/User/` | the seven `*.User.cs` partial classes, as Unity's Quantum projects have them |
| `QuantumUser/Simulation/Template/` | the template's gameplay: `Template.qtn`, `TemplateConfig`, `RuntimeConfig.Template.cs`, `PlayerSystem2D/3D`, `TeleportSystem2D/3D`, `CoinSystem2D/3D` |
| `QuantumUser/Simulation/Generated/` | the code generator's output for `Template.qtn` |
| `QuantumUser/Resources/` | the game's `SimulationConfig.tres` (Quantum's defaults, and the two controller configs as its default character controllers), `CharacterController2DConfig.tres`, `CharacterController3DConfig.tres`, `SessionConfig.tres` (the `QuantumSessionConfig` both levels share: `PlayerCount` 2, 60 ticks per second) and `QuantumServerSettings.tres` (the Photon connection of an online start, with an empty AppId) |
| `QuantumUser/QuantumAssetIndex.tres` | the asset index: the template's assets, baked view scenes, the levels' map entity views and the scene records |
| `QuantumUser/Baked/` | the bake outputs: each level's `Map`, the 3D level's mesh `BinaryData`, each coin entity prototype scene's `EntityPrototype` |
| `Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests/Template/` | the `FrameEmulator` tests of the template's systems |
| `Template/` | this README, `Level2D.tscn`, `Level3D.tscn`, `TemplateInput.cs`, `Assets/` (`SystemsConfig2D/3D.tres`, `TemplateConfig2D/3D.tres`) and `Views/` (`Character2D/3D.tscn`, the coin entity prototype scenes `Coin2D/3D.tscn`, `CharacterView2D/3D.cs`, `PlayerColors.cs`) |

## Play it

Install by `docs/guide/install.md` (or the addon's `README.md`, "Install into a game"), build, open the project in
the editor with the Quantum plugin enabled, open `Template/Level2D.tscn` or `Template/Level3D.tscn` and run it with
Run Current Scene (F6). Player 1 moves with W, A, S, D, player 2 with the arrow keys. Walk into a wall: it stops you.
Walk onto a pad: you appear on the other one.

The first play rebakes the template's scenes once (the two levels, the two coin entity prototype scenes and the two character view
scenes): bake times are kept per machine, in `.godot/`, and a new game has none yet. The views, maps and entity prototypes come
out the same, and the shipped index and `QuantumUser/Baked/` do not change. Commit both with the game.

## Play it online

Both levels' starters use `QuantumUser/Resources/QuantumServerSettings.tres`. Put your Quantum 3 AppId in it, or
leave it empty and set the `QUANTUM_APP_ID` environment variable before you start the editor. In "Debug > Customize
Run Instances", turn on "Enable Multiple Instances", set the count to 2 and put `--quantum-online` in the main run
arguments, then run a level: each instance joins the same room (derived from your machine and the project name) with
one local player, the first of the starter's `Players`, and Quantum assigns each its own player. Add
`--quantum-local-players=2` to an instance for two players on its keyboard. The arguments are described in
`addons/quantum/Runtime/Online/README.md`.

## How it works

**Gameplay** (`QuantumUser/Simulation/Template/`, never references Godot). `Template.qtn` declares the input (`Move`,
a direction of length up to 1), the components `PlayerCharacter` (`Player`, `ArrivedAt`), `TeleportPad` (`Target`,
`Radius`) and `Coin` (`TimeLeft`) and the global `CoinTimer`. `TemplateConfig` is the asset with the settings: the
character view GUID, the coin entity prototype (`AssetRef<EntityPrototype>`), the speed, the extents of the area coins appear in,
the coin interval and the pickup radius; `RuntimeConfig.TemplateConfig` names it. Per variant:

- `PlayerSystem2D` / `PlayerSystem3D`: on `ISignalOnPlayerAdded`, a character with `Transform2D` / `Transform3D`, a
  `PlayerCharacter`, a `View` of `CharacterView` and Quantum's built-in `CharacterController2D` / `CharacterController3D`
  (its config is the `SimulationConfig`'s default one), spread along x. Each tick it moves by `Move` (each axis clamped
  to [-1, 1] first, because input comes from the players' machines, then the length to 1) at `CharacterSpeed`; the
  controller's raw movement query (`ComputeRawMovement`) gives the correction out of the level's static colliders,
  applied as the controller's own `Move()` applies it, so the walls stop the character. `Move()` itself is not used: it
  steers like a side-scroller in 2D and adds gravity and acceleration, and this game is top-down. 3D moves on the
  ground: `Move.Y` is z, y stays 0.
- `TeleportSystem2D` / `TeleportSystem3D`: a character within a pad's `Radius` is teleported (`Transform*.Teleport`, so
  its view snaps) to the pad's `Target`; that pad becomes its `ArrivedAt` and does not send it back until the
  character has left it.
- `CoinSystem2D` / `CoinSystem3D`: destroys each coin whose time is up or that a character reached, then creates a
  coin from the coin entity prototype with `f.Create(CoinPrototype)` at an `f.RNG` place every `CoinInterval` seconds, the first
  one in the first tick. The entity prototype gives the coin its `Coin` with `TimeLeft` 5 and its view.

`SystemsConfig2D.tres` lists Quantum's `CullingSystem2D` (prediction culling with area nodes, first so the systems
after it skip what it culls), `PhysicsSystem2D` (the physics the controller queries) and
`EntityPrototypeSystem` (which creates the map entities), then `PlayerSystem2D`, `TeleportSystem2D` and `CoinSystem2D`;
`SystemsConfig3D.tres` the 3D set. Nothing else runs. The levels have no `PredictionArea2D`/`PredictionArea3D`, so
nothing is culled: add one under a camera or character to cull what is far from it in predicted frames online
(`addons/quantum/Runtime/Culling/README.md`); local sessions have only verified frames and never cull. The template
has no physics material: the characters have no collider, and the statics use Quantum's built-in default material
data.

**Levels.** Each level is a Quantum map built in Godot, baked into `QuantumUser/Baked/` on save and before play:

- a `QuantumMap` node, `Map`, named by the session starter's `Map`;
- static walls around the arena, `StaticBody2D` / `StaticBody3D` nodes the characters collide with: in 2D three box
  walls and a right wall that is a `CollisionPolygon2D` (a pentagon pointing into the arena); in 3D three box walls and
  a right wall that is a `ConcavePolygonShape3D`, a mesh static, so the 3D level also bakes a `BinaryData`;
- two teleport pads, `PadA` and `PadB`: map entities, each an entity node with a `QuantumEntityPrototype`, whose
  embedded component list holds a `TeleportPad` whose `Target` is the other pad's node path (`../../PadB`), and a
  `QuantumEntityView`. The view manager binds these placed views to the map entities instead of spawning views;
- a `QuantumSessionStarter` (local, two local players, the shared `QuantumUser/Resources/SessionConfig.tres`, the `SimulationConfig`,
  the variant's `SystemsConfig` and `TemplateConfig`, and the `QuantumServerSettings` for an online start), the
  `TemplateInput` node, an `EntityViewManager`, a camera and the addon's stats overlay (`Stats`, an instance of
  `addons/quantum/Runtime/Stats/QuantumStats.tscn`); the 3D level adds a light and a floor.

Player 1 starts at x = -1 and player 2 at x = 1; the pads sit in the lower corners, away from both.

**Input.** `TemplateInput` answers `CallbackPollInput` on the main thread, inside the runner's `Service()`. It reads
the keys directly with `Godot.Input.IsPhysicalKeyPressed`, so it needs no input action in the game's `project.godot`,
which the template does not touch: slot 0 W, A, S, D, slot 1 the arrow keys. In 2D the keys move along the screen
(Quantum's y is up); in 3D, with its `Camera` set, along the ground relative to that camera. A game with its own input
replaces it, typically with input actions.

**Views and entity prototype scenes.** Each character view scene has a `Node2D` or `Node3D` root with the visuals and a `View` child:
`CharacterView2D` / `CharacterView3D` (in `OnActivate` they read the entity's `PlayerCharacter` and show the player's
number and colour). The coin scenes `Coin2D.tscn` and `Coin3D.tscn` are entity prototype scenes: beside the root's `View` (Quantum
Godot's `QuantumEntityView`, the scene's self-view) they have a `Prototype` node with the coin's components, and the
baker turns each into an `EntityPrototype` whose GUID is the `TemplateConfig`'s `CoinPrototype`. The views' base class
moves the root to the entity's pose; the manager spawns a view when an entity with its GUID appears and frees it
when the entity is destroyed. The GUIDs of the views and entity prototypes are in the scenes (`ViewGuid`, `PrototypeGuid`), and
the character views' and coin entity prototypes' in the `TemplateConfig` assets.

To build your own game, keep `Quantum.Dotnet/`, `QuantumUser/Simulation/User/`, `Generated/`, `QuantumUser/Resources/`
(the `SimulationConfig` and the controller configs it names), and replace the three `Template/` folders with your own:
`Template/`, `QuantumUser/Simulation/Template/` and `Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests/Template/`, whose
tests use the template's systems. The code generator then rewrites `Generated/` from your `.qtn` files, and "Bake All
Scenes" (Project → Tools → Quantum) removes the template's records and outputs.

## How to test

```bash
dotnet run --project Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests -- --where "namespace == Quantum.Template.Tests"
```

`Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests/Template/`, for 2D and 3D, on a map built in code (box walls, in 2D
also a polygon wall, and two linked pads as map entities) and a coin entity prototype built in code: the start of each character,
its view and its controller; the move at the configured speed; the clamp of `Move`, also of a value whose length
overflows; the walls stop a character held against them and keep it inside; the pads are the map's entities, linked to
each other; a character on a pad is teleported to the other once and not sent back while on it, again after it left,
and one off the pads is left alone; a coin from the entity prototype per interval inside the area with the entity prototype's view, at
different places; a coin destroyed after the entity prototype's lifetime, collected by a character within the pickup radius and
kept by one outside it.

In the Quantum Godot repository, `tools/check.cs` assembles a game from this template as the install guide does,
builds it with no warning, runs these tests, imports it, bakes it as the first play does and with "Bake All Scenes"
(the shipped index and `QuantumUser/Baked/` must stay byte-identical), and plays each level headless for 420 ticks
with D and the up arrow held: the pads' views must be bound, the characters held at rest inside the walls, and views
must spawn, move and despawn (`tools/README.md`, `project/tests/Template/`).

## Threading

Systems run on the main thread (`SystemMainThread`); `TemplateInput` and the views run on Godot's main thread inside
`Service()`.
