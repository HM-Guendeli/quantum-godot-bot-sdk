namespace Quantum {
  using System;
  using System.Collections.Generic;
  using Godot;
  using Photon.Deterministic;

  /// <summary>
  /// Keeps one <see cref="QuantumEntityView"/> per Quantum entity with a view, a de-bloated port of Unity's
  /// <c>QuantumEntityViewUpdater</c> (DEC-034). Placed once in the game scene, it observes one game: the first that
  /// raises <see cref="CallbackGameInit"/> while it has none, or, when it enters the tree after the start, the running
  /// <see cref="QuantumRunner.Default"/> game; <see cref="SetGame"/> switches games.
  /// <para>
  /// On every <see cref="CallbackUpdateView"/> of its game it walks the verified frame (views bound to verified data)
  /// and the predicted frame (all others). Each pass walks the <c>View</c> components, past the entities
  /// <see cref="Culling"/> leaves out: it creates a view for a new entity, recreates one whose <c>View.Current</c>
  /// changed and destroys one whose <c>View.Current</c> was revoked. Then it binds the map entities
  /// (<see cref="MapEntityLink"/>) to the views placed in the level, which it finds with <see cref="QuantumMap.Find"/>,
  /// and that level shows and hides the visuals of its toggleable statics as the predicted frame enables and disables
  /// them (<see cref="QuantumMap.UpdateStatics"/>, DEC-148). Polling keeps the views and visuals right through
  /// rollbacks (R004 F1). Views of entities that are no longer seen are destroyed on
  /// <see cref="CallbackUpdateViewAfterEvents"/>, so event handlers of this update still find them. When the game is
  /// destroyed, or the manager leaves the tree, every view is deactivated and released at once.
  /// </para>
  /// <para>
  /// A view scene is found by the GUID of <c>View.Current</c> in the asset index's view registry
  /// (<see cref="QuantumAssetDB.TryGetView"/>, DEC-036) and loaded once while the game is observed; nothing is ever
  /// loaded from a path in simulation data. The manager owns the scenes it loads: they are loaded past Godot's resource
  /// cache (<c>CacheMode.Ignore</c>; their dependencies still come from it) and disposed when the manager forgets them,
  /// so no scene is left in the cache with only a C# wrapper, where the next load of its path crashes once the GC
  /// collected the wrapper (X008, S002: <c>docs/known-godot-issues/godot-dotnet-collected-wrapper-reload-crash.md</c>).
  /// Spawned instances are children of the manager, which frees them, keeps them for reuse (<see cref="Pooling"/>) or
  /// gets and returns them through a <see cref="Provider"/>; the nested members of an entity prototype's group bind to the views at
  /// the registry entry's nested paths inside the root's instance. Map entity views
  /// and nested member views are <em>bound</em>: the manager never instantiates or frees them, it hides their target when
  /// their entity goes away, and they write their target's global transform. Once the views exist, a view update
  /// allocates no managed memory. Main thread, inside <c>Service()</c>.
  /// </para>
  /// <para>
  /// Every view shows its entity's pose between the last two predicted ticks plus its decaying misprediction error, as
  /// Unity 3.1's <c>ExponentialDecay</c> mode (<c>c2dee6d5</c>, DEC-010). The manager keeps the ticks in its
  /// <see cref="EntityViewTransformHistory"/>, which records them from the game's <see cref="CallbackCopyPreviousPredicted"/>
  /// and <see cref="CallbackCopyPreviousUpdatePredicted"/> for the views that move a target, and drops them on a game
  /// switch and a resync. Once per update it computes <c>α = 1 − exp(−Δt / τ)</c> for the Auto smoothing times of the
  /// error, <c>τ</c> = one tick (<c>1 / UpdateFPS</c>) and <see cref="CulledSmoothTimeFactor"/> ticks, and each view
  /// applies one of them or its own <see cref="QuantumEntityView.SmoothTime"/>
  /// (<see cref="QuantumEntityView.SmoothTimeMode"/>). <c>Δt</c> runs on the simulation's clock (DEC-093):
  /// <see cref="Node.GetProcessDeltaTime"/> when the observed runner uses <see cref="SimulationUpdateTime.EngineDeltaTime"/>,
  /// the real time since the previous view update otherwise.
  /// </para>
  /// <para>
  /// Game code may change the manager from any call the manager makes (<see cref="SetGame"/>, removing or freeing the
  /// manager, freeing views). Each walk that calls game code iterates a list it owns and stops when the manager was
  /// released or switched games meanwhile; the next update starts over (DEC-097).
  /// </para>
  /// </summary>
  [GlobalClass]
  public partial class EntityViewManager : Node {
    readonly Dictionary<EntityRef, QuantumEntityView> _views = new();
    readonly Dictionary<AssetGuid, (PackedScene Scene, QuantumViewEntry Entry)> _scenes = new();
    readonly List<EntityRef> _unseen = new();
    readonly List<QuantumEntityView> _updating = new();
    readonly List<(EntityRef Entity, AssetGuid Guid)> _deferred = new();
    readonly EntityViewTransformHistory _history = new();

    /// <summary>With <see cref="Pooling"/>: the released spawned views per view GUID, their instances out of the tree.</summary>
    readonly Dictionary<AssetGuid, Stack<QuantumEntityView>> _pool = new();
    QuantumAssetDB _registry;
    QuantumRunner _runner;
    bool _runnerResolved;
    ulong _previousUpdateUsec;
    bool _teleport;
    int _generation;

    /// <summary>The level found last, whose views the map entities of its map bind to.</summary>
    MapEntityLevel _level = new();

    /// <summary>
    /// The level found before <see cref="_level"/>, still used while a frame plays its map: during a map change the
    /// verified frame plays the old map while the predicted one plays the new.
    /// </summary>
    MapEntityLevel _previousLevel = new();

    /// <summary>The map whose missing level was logged last.</summary>
    AssetGuid _missingLevelLogged;

    /// <summary>Changes when the manager is released or switches games; a walk that sees it change stops.</summary>
    int _version;

    /// <summary>
    /// The group every manager is in while in the tree, so the state inspector (<see cref="QuantumStateReplyBuilder"/>)
    /// finds the view of an entity without walking the tree.
    /// </summary>
    internal const string Group = "quantum_entity_view_managers";

    public EntityViewManager() {
      AddToGroup(Group);
    }

    /// <summary>
    /// The Auto smoothing time of a culled entity's misprediction error in ticks
    /// (<see cref="EntityViewSmoothTimeMode.Auto"/>); a predicted entity's is one tick. A culled entity advances only when
    /// verified ticks arrive, in network bursts, so its error decays more slowly (Unity uses 3, <c>EVU:460</c>).
    /// </summary>
    public const float CulledSmoothTimeFactor = 4;

    /// <summary>
    /// Keeps the instances of removed views for the next entity with the same view GUID instead of freeing them (R004
    /// F7): the instance leaves the tree and waits in one stack per GUID, at most as many as were alive at once, until
    /// the game is destroyed or the manager leaves the tree. A reused view gets <c>_EnterTree</c> and
    /// <see cref="QuantumEntityView.OnActivate"/> again, not <c>_Ready</c>, and snaps to its new entity's pose; whatever
    /// else game code changed on the instance stays. <c>ManualDisposal</c> views are never pooled.
    /// </summary>
    [Export] public bool Pooling;

    /// <summary>
    /// A node that implements <see cref="IEntityViewProvider"/> and then makes and takes back every spawned view; the
    /// manager neither pools nor frees them. Set it before the manager spawns views, in the scene or before it enters
    /// the tree.
    /// </summary>
    [Export] public Node Provider;

    /// <summary>
    /// Which entities get a view at all (Unity's <c>QuantumEntityViewUpdater.Culling</c>): every entity
    /// (<see cref="EntityViewCulling.All"/>, the default), the entities prediction culling keeps in the predicted frame
    /// (<see cref="EntityViewCulling.Predicted"/>), or those <see cref="CullingFilter"/> lets in
    /// (<see cref="EntityViewCulling.Custom"/>). A left-out entity is never instantiated or bound; a left-out entity's
    /// view goes after the events, pooled with <see cref="Pooling"/>, and comes back when the entity is in again. A change
    /// applies from the next view update.
    /// </summary>
    [Export] public EntityViewCulling Culling;

    /// <summary>
    /// With <see cref="EntityViewCulling.Custom"/>: whether an entity gets a view, asked for every entity with a
    /// <c>View</c> and every map entity in each view update, with the frame of the pass (verified, then predicted) the
    /// entity is found in. Group members follow their root. It only decides, and should not allocate, as it runs for every
    /// entity in every view update; one that switches games or releases the manager ends the walk.
    /// <see langword="null"/>: every entity.
    /// </summary>
    public Func<Frame, EntityRef, bool> CullingFilter;

    /// <summary>
    /// Emitted after a view was spawned or bound and activated; at spawn rate, never per frame (DEC-027).
    /// </summary>
    [Signal] public delegate void ViewSpawnedEventHandler(QuantumEntityView view);

    /// <summary>
    /// Emitted after a view was deactivated, before it is freed, pooled, returned to the <see cref="Provider"/> or hidden
    /// (or, with <c>ManualDisposal</c>, forgotten).
    /// </summary>
    [Signal] public delegate void ViewDespawnedEventHandler(QuantumEntityView view);

    /// <summary>The observed game, or <see langword="null"/>.</summary>
    public QuantumGame Game { get; private set; }

    /// <summary>The predicted ticks the views interpolate between and measure their misprediction with.</summary>
    internal EntityViewTransformHistory TransformHistory => _history;

    /// <summary>
    /// Subscribes to the game callbacks and, without a game, observes the running <see cref="QuantumRunner.Default"/>
    /// game, for a manager in a scene loaded while a session runs.
    /// </summary>
    public override void _EnterTree() {
      _previousUpdateUsec = Time.GetTicksUsec();
      QuantumCallback.Subscribe(this, (CallbackGameInit c) => OnGameInit(c.Game), onlyWhileProcessing: false);
      QuantumCallback.Subscribe(this, (CallbackGameDestroyed c) => Release(), IsObserved, onlyWhileProcessing: false);
      QuantumCallback.Subscribe(this, (CallbackCopyPreviousPredicted c) => _history.RecordPrevious(c.Frame), IsObserved);
      QuantumCallback.Subscribe(this, (CallbackCopyPreviousUpdatePredicted c) => _history.RecordCorrected(c.Frame), IsObserved);
      QuantumCallback.Subscribe(this, (CallbackGameResynced c) => _history.Reset(), IsObserved, onlyWhileProcessing: false);
      QuantumCallback.Subscribe(this, (CallbackUpdateView c) => OnUpdateView(c.Game), IsObserved);
      QuantumCallback.Subscribe(this, (CallbackUpdateViewAfterEvents c) => OnUpdateViewAfterEvents(), IsObserved);
      if (Provider != null && Provider is not IEntityViewProvider) {
        Log.Error(ProviderTypeMessage());
      }
      if (Game == null && QuantumRunner.Default?.Game is { } running) {
        SetGame(running);
      }
    }

    /// <summary>Unsubscribes, deactivates and releases every view and forgets the game.</summary>
    public override void _ExitTree() {
      QuantumCallback.UnsubscribeListener(this);
      Release();
    }

    /// <summary>
    /// Observes <paramref name="game"/>, as Unity's <c>SetCurrentGame</c> (<c>EVU:162</c>): when it replaces another
    /// game, every view stays bound to its entity and gets <c>OnGameChanged</c>; the next view update keeps the views of
    /// the entities the new game has and removes the others.
    /// </summary>
    public void SetGame(QuantumGame game) {
      if (game == null) {
        throw new System.ArgumentNullException(nameof(game));
      }
      if (game == Game) {
        return;
      }
      var previous = Game;
      Game = game;
      ++_version;
      // The new game may use another asset database, runner and map.
      _registry = null;
      ForgetScenes();
      _runner = null;
      _runnerResolved = false;
      ForgetLevel();
      _history.Reset();
      if (previous == null) {
        return;
      }
      _unseen.Clear();
      var version = _version;
      foreach (var view in ValidViews()) {
        view.GameChanged(game);
        if (_version != version) {
          // Game code switched again or released the manager; that call has notified the views.
          return;
        }
      }
    }

    /// <summary>
    /// Makes every view snap to its entity's pose in the newest predicted tick on the next view update, without
    /// interpolation and dropping its misprediction error (Unity's <c>TeleportAllEntities</c>, <c>EVU:153-155</c>), for
    /// example after the camera cut to another place.
    /// </summary>
    public void TeleportAll() {
      _teleport = true;
    }

    /// <summary>The view of <paramref name="entity"/>, or <see langword="null"/>. O(1).</summary>
    public QuantumEntityView GetView(EntityRef entity) {
      return _views.TryGetValue(entity, out var view) && IsInstanceValid(view) ? view : null;
    }

    bool IsObserved(IDeterministicGame game) {
      return game != null && game == Game;
    }

    void OnGameInit(QuantumGame game) {
      if (Game == null) {
        SetGame(game);
      }
    }

    /// <summary>
    /// The sync pass (<c>EVU:414-483</c>): verified then predicted frame, the level's orphaned map entity views, then
    /// the transform and lifecycle update of every seen view (<c>EVU:457-491</c>); the others are destroyed after the
    /// events.
    /// </summary>
    void OnUpdateView(QuantumGame game) {
      var deltaTime = SmoothingDeltaTime(game);
      var predicted = game.Frames.Predicted;
      if (predicted == null) {
        return;
      }
      ++_generation;
      var version = _version;
      var verified = game.Frames.Verified;
      if (verified != null && !Sync(game, verified, EntityViewBindBehaviour.Verified, version)) {
        return;
      }
      if (!Sync(game, predicted, EntityViewBindBehaviour.NonVerified, version)) {
        return;
      }
      if (!HideOrphans(_level, version) || !HideOrphans(_previousLevel, version)) {
        return;
      }
      if (!UpdateStatics(game, predicted, version)) {
        return;
      }

      _unseen.Clear();
      _updating.Clear();
      foreach (var (entity, view) in _views) {
        if (view.SeenGeneration != _generation || !IsInstanceValid(view)) {
          _unseen.Add(entity);
        } else if (view.GroupRoot == null) {
          // A nested member updates right after its root, which moves the member's parent space.
          _updating.Add(view);
        }
      }

      var smoothTime = 1f / game.Session.SessionConfig.UpdateFPS;
      var update = new EntityViewUpdateParameter {
        DeltaTime = deltaTime,
        Alpha = DecayAlpha(deltaTime, smoothTime),
        CulledAlpha = DecayAlpha(deltaTime, smoothTime * CulledSmoothTimeFactor),
        InterpolationFactor = game.InterpolationFactor,
        CorrectErrors = game.Session.IsPredicted,
        Teleport = _teleport,
      };
      _teleport = false;
      for (var i = 0; i < _updating.Count; ++i) {
        var view = _updating[i];
        // Game code may have freed a view earlier in this walk; the next sync replaces it.
        if (!IsInstanceValid(view)) {
          continue;
        }
        _history.Sync(view, view.UsesTransformHistory);
        view.UpdateView(predicted, update);
        if (_version != version) {
          break;
        }
        var members = view.Members;
        if (members == null) {
          continue;
        }
        for (var m = 0; m < members.Length; ++m) {
          var member = members[m];
          if (member != null && IsInstanceValid(member) && member.Manager == this && member.SeenGeneration == _generation) {
            _history.Sync(member, member.UsesTransformHistory);
            member.UpdateView(predicted, update);
            if (_version != version) {
              break;
            }
          }
        }
        if (_version != version) {
          break;
        }
      }
      _updating.Clear();
    }

    void OnUpdateViewAfterEvents() {
      var version = _version;
      for (var i = 0; i < _unseen.Count; ++i) {
        if (_views.Remove(_unseen[i], out var view)) {
          Despawn(view);
          if (_version != version) {
            // Released or switched games: _unseen was cleared.
            return;
          }
        }
      }
      _unseen.Clear();
    }

    /// <summary>
    /// The exponential decay factor <c>1 − exp(−Δt / τ)</c> for <paramref name="deltaTime"/> and the time constant
    /// <paramref name="tau"/>, both in seconds (<c>EV:1020-1021</c>): the fraction of a view's misprediction error removed in
    /// one update, frame-rate independent. A time constant of 0 removes it all; no time removes nothing.
    /// </summary>
    internal static float DecayAlpha(double deltaTime, double tau) {
      if (!(tau > 0)) {
        return 1;
      }
      return deltaTime > 0 ? (float)(1 - Math.Exp(-deltaTime / tau)) : 0;
    }

    /// <summary>
    /// The smoothing time of this view update (DEC-093): the process delta when the game's runner uses
    /// <see cref="SimulationUpdateTime.EngineDeltaTime"/> (scaled by <c>Engine.TimeScale</c>, as the simulation is),
    /// otherwise the real time since the previous view update, as those modes advance the simulation in real time.
    /// </summary>
    double SmoothingDeltaTime(QuantumGame game) {
      var now = Time.GetTicksUsec();
      var realDelta = (now - _previousUpdateUsec) / 1_000_000.0;
      _previousUpdateUsec = now;
      if (!_runnerResolved) {
        _runner = QuantumRunner.FindRunner(game);
        _runnerResolved = true;
      }
      return _runner?.DeltaTimeType == SimulationUpdateTime.EngineDeltaTime ? GetProcessDeltaTime() : realDelta;
    }

    /// <summary>
    /// One pass over <paramref name="frame"/> for the views bound to <paramref name="pass"/> (<c>EVU:584-621</c>): the
    /// <c>View</c> walk, then the map entities (<c>EVU:549-571</c>), each past the entities <see cref="Culling"/> leaves
    /// out (<see cref="IsLeftOut"/>), whose views are not marked seen and go after the events. The registry entry gives a
    /// new GUID's bind behaviour, so no scene is loaded to decide. Returns <see langword="false"/> when game code released
    /// the manager or switched games during a culling filter, spawn, bind or destroy.
    /// </summary>
    bool Sync(QuantumGame game, Frame frame, EntityViewBindBehaviour pass, int version) {
      _deferred.Clear();
      var culling = Culls(pass);
      foreach (var (entity, component) in frame.GetComponentIterator<View>()) {
        if (culling) {
          var leftOut = IsLeftOut(frame, entity);
          if (_version != version) {
            return false;
          }
          if (leftOut) {
            continue;
          }
        }
        var guid = component.Current.Id;
        var found = TryGetScene(guid, entity, out var scene);
        if (_views.TryGetValue(entity, out var view)) {
          if (!IsInstanceValid(view)) {
            // Freed by game code: forget it (and its members) and create a new one.
            _views.Remove(entity);
            Despawn(view);
            if (_version != version) {
              return false;
            }
          } else {
            var bindBehaviour = found && guid != view.ViewAsset ? scene.Entry.BindBehaviour : view.BoundTo;
            if (bindBehaviour != pass) {
              continue;
            }
            if (!found) {
              if (view.Instance == null) {
                // A map entity or nested member: its binding is not the View's to revoke.
                continue;
              }
              // View.Current revoked (or unknown): destroyed at once, not after the events.
              _views.Remove(entity);
              Despawn(view);
              if (_version != version) {
                return false;
              }
              continue;
            }
            if (guid == view.ViewAsset) {
              if (!MarkSeen(game, frame, entity, view, version)) {
                return false;
              }
              continue;
            }
            _views.Remove(entity);
            Despawn(view);
            if (_version != version) {
              return false;
            }
          }
        }
        if (found && scene.Entry.BindBehaviour == pass) {
          if (scene.Entry.Nested.Length > 0 && !frame.Has<EntityGroup>(entity)) {
            // Maybe a group member whose View names its root's view, which binds it; decided after the walk.
            _deferred.Add((entity, guid));
            continue;
          }
          if (!SpawnAndMarkSeen(game, frame, entity, guid, scene, version)) {
            return false;
          }
        }
      }

      for (var i = 0; i < _deferred.Count; ++i) {
        var (entity, guid) = _deferred[i];
        if (_views.ContainsKey(entity) || !TryGetScene(guid, entity, out var scene)) {
          continue;
        }
        if (!SpawnAndMarkSeen(game, frame, entity, guid, scene, version)) {
          return false;
        }
      }
      _deferred.Clear();

      return BindMapEntities(game, frame, pass, version);
    }

    /// <summary>
    /// Whether <see cref="Culling"/> applies to the <paramref name="pass"/>: Custom to both, Predicted only to the
    /// predicted frame's (<see cref="EntityViewBindBehaviour.NonVerified"/>), as Unity's view culling sample reuses
    /// prediction culling for non-verified views only; verified-bound views are never culled by it.
    /// </summary>
    bool Culls(EntityViewBindBehaviour pass) {
      return Culling == EntityViewCulling.Custom || (Culling == EntityViewCulling.Predicted && pass == EntityViewBindBehaviour.NonVerified);
    }

    /// <summary>
    /// Whether <see cref="Culling"/> leaves <paramref name="entity"/>, found in <paramref name="frame"/>, without a view
    /// (Unity's <c>IQuantumEntityViewCulling</c> iterators, <c>EVU:529-572</c>, as a per-entity test). Predicted:
    /// prediction culling culls it in the predicted frame. Custom: the filter says no. Only called where
    /// <see cref="Culls"/> is true.
    /// </summary>
    bool IsLeftOut(Frame frame, EntityRef entity) {
      if (Culling == EntityViewCulling.Predicted) {
        return frame.IsCulled(entity);
      }
      return CullingFilter != null && CullingFilter(frame, entity) == false;
    }

    bool SpawnAndMarkSeen(QuantumGame game, Frame frame, EntityRef entity, AssetGuid guid,
      (PackedScene Scene, QuantumViewEntry Entry) scene, int version) {
      var spawned = Spawn(game, frame, entity, guid, scene);
      if (_version != version) {
        return false;
      }
      return spawned == null || MarkSeen(game, frame, entity, spawned, version);
    }

    /// <summary>
    /// Binds every map entity of <paramref name="frame"/> whose level view belongs to <paramref name="pass"/> to that
    /// view (<c>EVU:711-752</c>), or marks its bound view seen. An entity whose view was spawned from a <c>View</c>
    /// component is the <c>View</c> walk's. Returns <see langword="false"/> when game code released the manager or
    /// switched games.
    /// </summary>
    bool BindMapEntities(QuantumGame game, Frame frame, EntityViewBindBehaviour pass, int version) {
      if (frame.ComponentCount<MapEntityLink>() == 0) {
        return true;
      }
      var level = FindLevel(game, frame);
      if (level == null) {
        return true;
      }
      var mapViews = level.Views;
      var culling = Culls(pass);
      foreach (var (entity, link) in frame.GetComponentIterator<MapEntityLink>()) {
        if (culling) {
          var leftOut = IsLeftOut(frame, entity);
          if (_version != version) {
            return false;
          }
          if (leftOut) {
            continue;
          }
        }
        if (_views.TryGetValue(entity, out var view)) {
          if (IsInstanceValid(view)) {
            if (view.Instance == null && view.GroupRoot == null && view.BoundTo == pass && !MarkSeen(game, frame, entity, view, version)) {
              return false;
            }
            continue;
          }
          _views.Remove(entity);
          Despawn(view);
          if (_version != version) {
            return false;
          }
        }

        var index = link.Index;
        if (index < 0 || index >= mapViews.Length) {
          if (!level.IndexErrorLogged) {
            level.IndexErrorLogged = true;
            Log.Error(MapEntityIndexMessage(entity, index, level.MapNode.GetPath(), mapViews.Length));
          }
          continue;
        }
        var mapView = mapViews[index];
        if (mapView == null || !IsInstanceValid(mapView) || mapView.BindBehaviour != pass) {
          continue;
        }
        if (mapView.Manager == this) {
          // Still bound to another entity, as after a restarted map (EVU:738-741).
          if (_views.TryGetValue(mapView.EntityRef, out var bound) && bound == mapView) {
            _views.Remove(mapView.EntityRef);
          }
          Despawn(mapView);
          if (_version != version) {
            return false;
          }
        }
        mapView.SetTargetVisible(true);
        _views.Add(entity, mapView);
        mapView.Activate(this, null, default, mapView.BindBehaviour, game, entity, frame);
        EmitSignal(SignalName.ViewSpawned, mapView);
        if (_version != version || !MarkSeen(game, frame, entity, mapView, version)) {
          return false;
        }
      }
      return true;
    }

    /// <summary>
    /// The level of <paramref name="frame"/>'s map, or <see langword="null"/>: a held level still in the tree for the
    /// frame's map or a dynamic map's source map (<c>EVU:551-558</c>), else the <see cref="QuantumMap"/> found for the map,
    /// then for the source map. Only a map the verified frame plays is final: a missing level is logged once for such a
    /// map and skipped silently for a predicted map change, which may still roll back and whose level the game loads once
    /// the change is verified (Unity skips both silently). For a game a <see cref="QuantumMapLoader"/> observes, the
    /// loader loads the verified frame's level and reports a missing one, so nothing is logged here, also while it loads.
    /// </summary>
    MapEntityLevel FindLevel(QuantumGame game, Frame frame) {
      var map = frame.MapAssetRef.Id;
      if (HeldLevel(map) is { } held) {
        return held;
      }
      var source = frame.Map is DynamicMap dynamicMap ? dynamicMap.SourceMap.Id : default;
      if (source.IsValid && HeldLevel(source) is { } heldSource) {
        return heldSource;
      }
      var node = QuantumMap.Find(map);
      var levelMap = map;
      if (node == null && source.IsValid) {
        node = QuantumMap.Find(source);
        levelMap = source;
      }
      if (node == null) {
        if (_missingLevelLogged != map && game.Frames.Verified is { } verified && verified.MapAssetRef.Id == map && !QuantumMapLoader.Observes(game)) {
          _missingLevelLogged = map;
          Log.Error(NoLevelMessage(map));
        }
        return null;
      }
      // The level found last stays held: the other frame may still play its map.
      (_level, _previousLevel) = (_previousLevel, _level);
      SetLevel(_level, node, levelMap);
      return _level;
    }

    MapEntityLevel HeldLevel(AssetGuid map) {
      return _level.Holds(map) ? _level : _previousLevel.Holds(map) ? _previousLevel : null;
    }

    /// <summary>
    /// Makes <paramref name="level"/> hold <paramref name="node"/>, the level of <paramref name="map"/>: reads its map
    /// entity view paths once (<see cref="QuantumAssetDB.GetMapEntityViews"/> allocates) and resolves them relative to the
    /// node; a path that is not a view is logged here, once per level found.
    /// </summary>
    void SetLevel(MapEntityLevel level, QuantumMap node, AssetGuid map) {
      var paths = Registry.GetMapEntityViews(map);
      var views = new QuantumEntityView[paths.Length];
      for (var i = 0; i < paths.Length; ++i) {
        if (paths[i].IsEmpty) {
          continue;
        }
        views[i] = node.GetNodeOrNull(paths[i]) as QuantumEntityView;
        if (views[i] == null) {
          Log.Error(MapEntityViewMessage(node.GetPath(), i, paths[i]));
        }
      }
      level.Set(node, map, views);
    }

    void ForgetLevel() {
      _level.Clear();
      _previousLevel.Clear();
      _missingLevelLogged = default;
    }

    /// <summary>
    /// Hides the views of <paramref name="level"/>, when it was found in this update, that no map entity bound, as Unity
    /// disables orphaned map entity views (<c>EVU:436-450</c>). Returns <see langword="false"/> when game code released
    /// the manager or switched games.
    /// </summary>
    bool HideOrphans(MapEntityLevel level, int version) {
      if (!level.HideOrphans) {
        return true;
      }
      level.HideOrphans = false;
      var mapViews = level.Views;
      for (var i = 0; i < mapViews.Length; ++i) {
        var view = mapViews[i];
        if (view != null && IsInstanceValid(view) && view.Manager != this) {
          view.SetTargetVisible(false);
          if (_version != version) {
            return false;
          }
        }
      }
      return true;
    }

    /// <summary>
    /// Lets the level of <paramref name="frame"/>'s map follow its toggleable statics (DEC-148,
    /// <see cref="QuantumMap.UpdateStatics"/>) when the asset index links any to that map. Only the baked map itself: a
    /// dynamic map has its own GUID, which no link names. Returns <see langword="false"/> when game code released the
    /// manager or switched games from a marker's signal.
    /// </summary>
    bool UpdateStatics(QuantumGame game, Frame frame, int version) {
      var map = frame.MapAssetRef.Id;
      if (Registry.GetStaticLinks(map).Length == 0) {
        return true;
      }
      var level = FindLevel(game, frame);
      if (level == null || level.Map != map) {
        return true;
      }
      level.MapNode.UpdateStatics(frame, Registry);
      return _version == version;
    }

    /// <summary>
    /// Stamps the view and the views of the entity's group members as seen in this update (<c>EVU:616-621</c>). A spawned
    /// root binds each member without a view to its nested view (<see cref="BindMember"/>): right after its spawn, and
    /// when a rollback brings back a member whose entity a misprediction removed, which released its view (Unity never
    /// binds it again). Returns <see langword="false"/> when game code released the manager or switched games.
    /// </summary>
    bool MarkSeen(QuantumGame game, Frame frame, EntityRef entity, QuantumEntityView view, int version) {
      view.SeenGeneration = _generation;
      var members = view.Members;
      foreach (var (member, index) in frame.GetEntityGroupIterator(entity)) {
        if (_views.TryGetValue(member, out var memberView)) {
          memberView.SeenGeneration = _generation;
        } else if (members != null && index < members.Length && !BindMember(game, frame, member, members[index], view, version)) {
          return false;
        }
      }
      return true;
    }

    /// <summary>
    /// The registry: <c>Game.ResourceManager</c> when that is a <see cref="QuantumAssetDB"/>, otherwise
    /// <see cref="QuantumAssetDB.Global"/> (a replay's asset copy has no views).
    /// </summary>
    QuantumAssetDB Registry => _registry ??= Game.ResourceManager as QuantumAssetDB ?? QuantumAssetDB.Global;

    /// <summary>
    /// The cached view scene and registry entry of <paramref name="guid"/>; on its first use the registry entry is read
    /// and the scene loaded. A GUID that is invalid gives none; one that is not in the registry, or whose scene does not
    /// load, is logged once and gives none while the game is observed.
    /// </summary>
    bool TryGetScene(AssetGuid guid, EntityRef entity, out (PackedScene Scene, QuantumViewEntry Entry) scene) {
      if (!guid.IsValid) {
        scene = default;
        return false;
      }
      if (!_scenes.TryGetValue(guid, out scene)) {
        scene = LoadScene(guid, entity);
        _scenes.Add(guid, scene);
      }
      return scene.Scene != null;
    }

    (PackedScene Scene, QuantumViewEntry Entry) LoadScene(AssetGuid guid, EntityRef entity) {
      if (!Registry.TryGetView(guid, out var entry)) {
        Log.Error(UnknownViewMessage(guid, entity));
        return default;
      }
      // The manager's own copy, past the cache: disposed when it is forgotten (ForgetScenes).
      var resource = ResourceLoader.Load(entry.ScenePath, "", ResourceLoader.CacheMode.Ignore);
      if (resource is not PackedScene packed) {
        resource?.Dispose();
        Log.Error(SceneNotLoadedMessage(guid, entry.ScenePath));
        return default;
      }
      return (packed, entry);
    }

    /// <summary>Disposes the view scenes the manager loaded and forgets them; the instances made from them live on.</summary>
    void ForgetScenes() {
      foreach (var (scene, _) in _scenes.Values) {
        scene?.Dispose();
      }
      _scenes.Clear();
    }

    /// <summary>
    /// Adds an instance of the view scene (<see cref="Acquire"/>) as a child of the manager and activates its view
    /// (<c>EVU:661-772</c>) with the frame the entity was found in, which snaps its target to the entity's predicted
    /// pose, and emits <see cref="ViewSpawned"/>. Marking the new view seen then binds the entity's group members to the
    /// nested views of the instance (<see cref="MarkSeen"/>).
    /// </summary>
    QuantumEntityView Spawn(QuantumGame game, Frame frame, EntityRef entity, AssetGuid guid,
      (PackedScene Scene, QuantumViewEntry Entry) scene) {
      var view = Acquire(guid, scene);
      if (view == null) {
        return null;
      }
      // The view is the scene's root or a direct child of it (the baker's rule).
      var instance = view.Owner ?? view;
      // Resolved once per instance; a reused instance keeps its members.
      view.Members ??= ResolveMembers(instance, guid, scene);
      AddChild(instance);
      _views.Add(entity, view);
      view.Activate(this, instance, guid, scene.Entry.BindBehaviour, game, entity, frame);
      EmitSignal(SignalName.ViewSpawned, view);
      return view;
    }

    /// <summary>
    /// The root view of an instance of <paramref name="scene"/> outside the tree: the provider's, else a pooled one of
    /// <paramref name="guid"/>, else of a new instance. A scene without a view at the entry's root is logged and
    /// forgotten, so its entities get no view while the game is observed.
    /// </summary>
    QuantumEntityView Acquire(AssetGuid guid, (PackedScene Scene, QuantumViewEntry Entry) scene) {
      if (Provider is IEntityViewProvider provider) {
        return provider.Acquire(guid, scene.Scene);
      }
      if (_pool.TryGetValue(guid, out var pooled)) {
        while (pooled.TryPop(out var view)) {
          // Game code may have freed a pooled view.
          if (IsInstanceValid(view)) {
            return view;
          }
        }
      }
      var instance = scene.Scene.Instantiate();
      if (instance.GetNodeOrNull(scene.Entry.Root) is QuantumEntityView created) {
        return created;
      }
      instance.Free();
      Log.Error(NoViewNodeMessage(guid, scene.Scene.ResourcePath, scene.Entry.Root));
      scene.Scene.Dispose();
      _scenes[guid] = default;
      return null;
    }

    /// <summary>
    /// The nested member views of a new instance, index-aligned with the entry's nested paths, or
    /// <see langword="null"/> when the entry lists none. A path that does not reach a view is logged and dropped from
    /// the cached entry (whose arrays the manager owns), so it is logged once per GUID.
    /// </summary>
    QuantumEntityView[] ResolveMembers(Node instance, AssetGuid guid, (PackedScene Scene, QuantumViewEntry Entry) scene) {
      var nested = scene.Entry.Nested;
      if (nested.Length == 0) {
        return null;
      }
      var members = new QuantumEntityView[nested.Length];
      for (var i = 0; i < nested.Length; ++i) {
        if (nested[i].IsEmpty) {
          continue;
        }
        members[i] = instance.GetNodeOrNull(nested[i]) as QuantumEntityView;
        if (members[i] == null) {
          Log.Error(NestedViewMessage(guid, scene.Scene.ResourcePath, i, nested[i]));
          nested[i] = new NodePath();
        }
      }
      return members;
    }

    /// <summary>
    /// Binds <paramref name="member"/>, a group member of <paramref name="root"/>'s entity that has no view, to
    /// <paramref name="view"/>, the root's nested view at the member's group index (<c>EVU:686-702</c>): the view shows its
    /// target, gets the root's GUID and bind behaviour and the frame of the root's pass, is marked seen, and lives and
    /// dies with the root's instance. A nested view still bound to another entity stays with it until it is released.
    /// Returns <see langword="false"/> when game code released the manager or switched games.
    /// </summary>
    bool BindMember(QuantumGame game, Frame frame, EntityRef member, QuantumEntityView view, QuantumEntityView root, int version) {
      if (view == null || !IsInstanceValid(view) || view.Manager == this) {
        return true;
      }
      view.GroupRoot = root;
      view.SetTargetVisible(true);
      _views.Add(member, view);
      view.SeenGeneration = _generation;
      view.Activate(this, null, root.ViewAsset, root.BoundTo, game, member, frame);
      EmitSignal(SignalName.ViewSpawned, view);
      return _version == version;
    }

    /// <summary>
    /// Deactivates <paramref name="view"/>, emits <see cref="ViewDespawned"/> and releases it (<c>EVU:774-818</c>): a
    /// spawned view's instance leaves the tree at once and goes to the <see cref="Provider"/>, or, with
    /// <see cref="Pooling"/> while a game is observed, to the pool, or is freed at the end of the frame; a bound view
    /// (map entity, nested member) has its target hidden; a <c>ManualDisposal</c> view is only forgotten. A spawned root
    /// first despawns its bound members, which go with its instance. A view freed by game code is skipped.
    /// </summary>
    void Despawn(QuantumEntityView view) {
      // Managed fields, readable and writable also when game code freed the view.
      _history.Unregister(view);
      var members = view.Members;
      if (members != null) {
        DespawnMembers(members);
      }
      if (!IsInstanceValid(view)) {
        return;
      }
      var instance = view.Instance;
      view.Deactivate();
      EmitSignal(SignalName.ViewDespawned, view);
      if (view.ManualDisposal) {
        return;
      }
      if (instance == null) {
        view.SetTargetVisible(false);
        return;
      }
      if (!IsInstanceValid(instance)) {
        return;
      }
      if (instance.GetParent() == this) {
        RemoveChild(instance);
      }
      if (Provider is IEntityViewProvider provider) {
        provider.Release(view);
      } else if (Pooling && Game != null && instance.GetParent() == null) {
        if (!_pool.TryGetValue(view.ViewAsset, out var pooled)) {
          pooled = new Stack<QuantumEntityView>();
          _pool.Add(view.ViewAsset, pooled);
        }
        pooled.Push(view);
      } else {
        instance.QueueFree();
      }
    }

    /// <summary>Frees the pooled instances and forgets them.</summary>
    void FreePool() {
      foreach (var pooled in _pool.Values) {
        foreach (var view in pooled) {
          // A view lives inside its instance, so a valid view has a valid instance.
          if (IsInstanceValid(view)) {
            view.Instance.QueueFree();
          }
        }
      }
      _pool.Clear();
    }

    /// <summary>
    /// Deactivates the members still bound to this manager and forgets them, with one <see cref="ViewDespawned"/> each;
    /// they stay as they are, as their root's instance goes. Each member is despawned at most once, also when a handler
    /// releases the manager or switches games: a member no longer in the manager's views is skipped.
    /// </summary>
    void DespawnMembers(QuantumEntityView[] members) {
      for (var i = 0; i < members.Length; ++i) {
        var member = members[i];
        if (member == null || !_views.TryGetValue(member.EntityRef, out var bound) || bound != member) {
          continue;
        }
        _views.Remove(member.EntityRef);
        _history.Unregister(member);
        if (IsInstanceValid(member)) {
          member.Deactivate();
          EmitSignal(SignalName.ViewDespawned, member);
        }
      }
    }

    /// <summary>
    /// Forgets the game, the level and every view and frees the pool, then despawns the views at once
    /// (<c>EVU:319-347</c>). The manager is detached before the first despawn, so game code that switches games or
    /// removes the manager from a despawn handler finds it empty, and every view is despawned exactly once. Map entity
    /// views are hidden, not freed; spawned views are freed, not pooled, as no game is observed.
    /// </summary>
    void Release() {
      var views = ValidViews();
      _views.Clear();
      FreePool();
      _unseen.Clear();
      _updating.Clear();
      _deferred.Clear();
      _history.Clear();
      ForgetScenes();
      _registry = null;
      _runner = null;
      _runnerResolved = false;
      _teleport = false;
      ForgetLevel();
      Game = null;
      ++_version;
      foreach (var view in views) {
        Despawn(view);
      }
    }

    internal string ProviderTypeMessage() {
      return $"{Name}: the Provider {Provider.Name} does not implement IEntityViewProvider; the manager makes and frees the views itself. Point Provider at a node whose script implements IEntityViewProvider.";
    }

    internal string UnknownViewMessage(AssetGuid guid, EntityRef entity) {
      return $"{Name}: the view asset {guid} of {entity} is not in the asset index's view registry; entities with it get no view. Bake the view scene.";
    }

    internal string SceneNotLoadedMessage(AssetGuid guid, string scenePath) {
      return $"{Name}: the view scene {scenePath} of the view asset {guid} does not load as a scene; entities with it get no view. Bake the view scene again.";
    }

    internal string NoViewNodeMessage(AssetGuid guid, string scenePath, NodePath root) {
      return $"{Name}: the view scene {scenePath} has no QuantumEntityView at {root}; entities with the view asset {guid} get no view. Bake the view scene again.";
    }

    internal string NestedViewMessage(AssetGuid guid, string scenePath, int index, NodePath path) {
      return $"{Name}: the view scene {scenePath} of the view asset {guid} has no QuantumEntityView at the nested path {path} (member {index}); that member gets no view. Bake the view scene again.";
    }

    internal string NoLevelMessage(AssetGuid map) {
      return $"{Name}: no QuantumMap in the tree has the map {map}; its map entities get no view and its toggleable statics no visual updates. Add the level to the tree, or a QuantumMapLoader that loads it, or bake the level again.";
    }

    internal string MapEntityIndexMessage(EntityRef entity, int index, NodePath level, int count) {
      return $"{Name}: the map entity {entity} has the MapEntityLink index {index}, but the level {level} has {count} map entity views; map entities outside them get no view. Bake the level again.";
    }

    internal string MapEntityViewMessage(NodePath level, int index, NodePath path) {
      return $"{Name}: the map entity view {index} of the level {level} is {path}, which is not a QuantumEntityView; that map entity gets no view. Bake the level again.";
    }

    /// <summary>
    /// A new list of the current views, for the rare walks (release, game switch) whose game code may start another
    /// such walk; the per-update walk reuses its own list instead.
    /// </summary>
    List<QuantumEntityView> ValidViews() {
      var views = new List<QuantumEntityView>(_views.Count);
      foreach (var view in _views.Values) {
        if (IsInstanceValid(view)) {
          views.Add(view);
        }
      }
      return views;
    }
  }
}
