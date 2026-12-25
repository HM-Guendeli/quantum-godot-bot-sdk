namespace Quantum {
  using System;
  using System.Collections.Generic;
  using Godot;
  using Photon.Deterministic;

  /// <summary>
  /// The node that makes a scene a view of a Quantum entity, a de-bloated port of Unity's <c>QuantumEntityView</c>
  /// (DEC-010, DEC-034, DEC-077). The <see cref="EntityViewManager"/> instantiates the view scene, or takes a view placed
  /// in the level (a map entity) or inside an entity prototype scene's instance (a nested group member), binds this node to one entity
  /// and calls its lifecycle: <see cref="OnActivate"/>, <see cref="OnUpdateView"/> on every view update,
  /// <see cref="OnDeactivate"/>, and <see cref="OnGameChanged"/> when the manager switches games. A view script derives
  /// from this class and reads <see cref="Game"/>, <see cref="EntityRef"/>, <see cref="PredictedFrame"/> and
  /// <see cref="VerifiedFrame"/> directly; other nodes of the scene get the same calls as
  /// <see cref="IEntityViewListener"/>s. Each call of the view and of each listener runs in its own
  /// <c>try</c>/<c>catch</c>: an exception is logged with the view's path and entity, and the other views go on.
  /// <para>
  /// On every view update the view first moves its <see cref="Target"/> to the entity's pose between the last two
  /// predicted ticks plus the decaying misprediction error (<see cref="Interpolate"/>, Unity 3.1 <c>c2dee6d5</c>), then
  /// calls the lifecycle. Poses go through <see cref="GodotSpace"/>:
  /// a <c>Transform3D</c> drives a <see cref="Node3D"/> target, a <c>Transform2D</c> a <see cref="Node2D"/> target. A
  /// spawned view writes their local <c>Position</c> and <c>Quaternion</c> or <c>Rotation</c>; under the manager, a plain
  /// <see cref="Node"/>, that is the scene's root space. A bound view (map entity, nested member) writes the global ones.
  /// </para>
  /// <para>
  /// Godot's <c>_Ready</c> replaces Unity's <c>OnInitialize</c>: it runs once per instance, before the first
  /// activation, when <see cref="Game"/> and <see cref="EntityRef"/> are not set yet. A script that overrides
  /// <c>_Ready</c> calls <c>base._Ready()</c>, which finds the listeners. The frames are valid during the lifecycle calls
  /// and are never kept. Main thread, inside <c>Service()</c>.
  /// </para>
  /// </summary>
  [GlobalClass]
  public partial class QuantumEntityView : Node {
    /// <summary>
    /// The node metadata (<c>true</c>) that marks a view as its own entity node in an exported game: the export removes
    /// the <see cref="QuantumEntityPrototype"/> child that marks it in the editor and sets this instead (DEC-124).
    /// </summary>
    internal static readonly StringName EntityNodeMeta = "quantum_entity_node";

    // A subscription names its type and id but not its dispatcher, so each dispatcher's are kept apart.
    readonly List<DispatcherSubscription> _eventSubscriptions = new();
    readonly List<DispatcherSubscription> _callbackSubscriptions = new();
    IEntityViewListener[] _listeners;
    DispatchableFilter _gameFilter;
    Node3D _target3D;
    Node2D _target2D;

    /// <summary>
    /// The predicted tick the target showed last, as it was then (Unity's <c>_displayedPredicted</c>): the next update
    /// compares it with the tick's corrected version. Invalid after activation, a game switch or a teleport of all views.
    /// </summary>
    EntityViewTransformData _displayed;

    // The misprediction error still shown on top of the interpolated pose: a Node3D target's, a Node2D target's.
    Vector3 _errorPosition;
    Quaternion _errorRotation = Quaternion.Identity;
    Vector2 _errorPosition2D;
    float _errorAngle;

    // The entity's teleport frames seen by the previous update, while _teleportFramesSeen.
    int _lastPositionTeleportFrame;
    int _lastRotationTeleportFrame;
    bool _teleportFramesSeen;

    /// <summary>
    /// The node that shows the entity, a <see cref="Node2D"/> or a <see cref="Node3D"/>; by default the parent, so the
    /// view node is a child of the visuals it moves. Resolved on activation.
    /// </summary>
    [Export] public NodePath Target = "..";

    /// <summary>
    /// Whether the view moves <see cref="Target"/>: it shows the entity's pose on activation and then, on every view
    /// update, the pose between the previous predicted tick and the newest one at the session's interpolation factor,
    /// plus the misprediction error, which decays with the smoothing time of <see cref="SmoothTimeMode"/> (Unity 3.1's
    /// <c>ExponentialDecay</c> mode, <c>c2dee6d5</c>). The target's current pose is never read: whatever a script wrote
    /// to it is overwritten. A teleport of the entity, also one a rollback adds or undoes, snaps and drops the error;
    /// <see cref="EntityViewManager.TeleportAll"/> and a game switch show the newest tick as it is. Off, the target is
    /// never written: the script moves it in <see cref="OnUpdateView"/>, which is how a game plugs in its own smoothing
    /// (DEC-010). Set it in the view scene: activation reads it to place the target and to turn its physics
    /// interpolation off; turned on later, the view shows the newest tick on its next update and interpolates from the
    /// update after.
    /// </summary>
    [Export] public bool Interpolate = true;

    /// <summary>
    /// Where the smoothing time of the misprediction error comes from (Unity's <c>OverrideSmoothTime</c>). Auto: the
    /// simulation delta time (1 / update rate) for a predicted entity, and 4 times that for a culled entity, which
    /// advances only when verified ticks arrive, in network bursts. Custom: <see cref="SmoothTime"/> for both.
    /// </summary>
    [Export] public EntityViewSmoothTimeMode SmoothTimeMode;

    /// <summary>
    /// The smoothing time in seconds when <see cref="SmoothTimeMode"/> is Custom: the time the view takes to correct
    /// about 63% of a misprediction. Shorter corrects faster but shows the corrections as jumps, longer is smoother but
    /// keeps the view off the predicted pose longer; 0 corrects at once. It does not delay the view: between
    /// corrections the view shows the predicted ticks.
    /// </summary>
    [Export(PropertyHint.Range, "0,0.5,0.001,or_greater,suffix:s")] public float SmoothTime = 0.05f;

    /// <summary>
    /// The GUID (<c>AssetGuid.Value</c>) of the <c>EntityView</c> asset this scene's root view is (DEC-057): an entity
    /// whose <c>View.Current</c> names it gets an instance of the scene. The editor plugin gives a view without a valid
    /// GUID a new one right before its scene is saved, also for a script derived from this class, which is not a tool
    /// script; an instanced scene keeps the GUIDs of its own file. "New" in the inspector fixes a GUID the baker reports
    /// as used by another scene.
    /// </summary>
    [Export(PropertyHint.None, AssetPropertyCodec.GuidHint)] public long ViewGuid;

    /// <summary>
    /// Whether the view is created for an entity of the predicted frame (<see cref="EntityViewBindBehaviour.NonVerified"/>)
    /// or only once the entity is in the verified frame. The baker copies it into the asset index, which the manager
    /// reads before it instantiates anything.
    /// </summary>
    [Export] public EntityViewBindBehaviour BindBehaviour;

    /// <summary>
    /// When the entity goes away the manager only forgets this view: it gets <see cref="OnDeactivate"/> and the
    /// <see cref="EntityViewManager.ViewDespawned"/> signal, keeps <see cref="Game"/> and <see cref="EntityRef"/>, stays
    /// in the tree and frees itself when done, for example after a death animation.
    /// </summary>
    [Export] public bool ManualDisposal;

    /// <summary>The game of the entity; set on activation and kept after deactivation.</summary>
    public QuantumGame Game { get; private set; }

    /// <summary>The entity this view shows; set on activation and kept after deactivation.</summary>
    public EntityRef EntityRef { get; private set; }

    /// <summary>The game's predicted frame, for visuals; <see langword="null"/> without a running game.</summary>
    public Frame PredictedFrame => Game?.Frames.Predicted;

    /// <summary>The game's verified frame, for what must never roll back; <see langword="null"/> without a running game.</summary>
    public Frame VerifiedFrame => Game?.Frames.Verified;

    /// <summary>The manager that binds this view; <see langword="null"/> while the view is not bound.</summary>
    public EntityViewManager Manager { get; private set; }

    /// <summary>The <c>View.Current</c> GUID the view was created for (manager bookkeeping).</summary>
    internal AssetGuid ViewAsset { get; private set; }

    /// <summary>The bind behaviour of the view's registry entry, which decides the frame that keeps it (manager bookkeeping).</summary>
    internal EntityViewBindBehaviour BoundTo { get; private set; }

    /// <summary>
    /// The root of the scene instance the manager frees: this node or one of its ancestors. <see langword="null"/> for a
    /// bound view (a map entity or a nested member), which the manager never frees, hides when its entity goes away, and
    /// which writes its target's global transform.
    /// </summary>
    internal Node Instance { get; private set; }

    /// <summary>
    /// For a spawned view whose registry entry lists nested paths: the views of its instance at those paths,
    /// index-aligned with <c>EntityPrototype.Nested</c>, null where a member has none (manager bookkeeping).
    /// </summary>
    internal QuantumEntityView[] Members;

    /// <summary>For a nested member's view: the spawned root view whose instance holds it (manager bookkeeping).</summary>
    internal QuantumEntityView GroupRoot;

    /// <summary>The manager's view update in which the entity was last seen.</summary>
    internal int SeenGeneration;

    /// <summary>
    /// <see cref="Target"/> as resolved on activation when it is a <see cref="Node3D"/>; null otherwise and while unbound.
    /// </summary>
    internal Node3D Target3D => _target3D;

    /// <summary>
    /// The view's slot in its manager's <see cref="EntityViewTransformHistory"/>, -1 while not registered; maintained by
    /// the history.
    /// </summary>
    internal int HistorySlot = -1;

    /// <summary>Whether the target is a <see cref="Node2D"/>, so the history records the entity's <c>Transform2D</c>.</summary>
    internal bool Shows2D => _target2D != null;

    /// <summary>Whether the view moves a target, so it needs the predicted ticks of the manager's history.</summary>
    internal bool UsesTransformHistory => Interpolate && (_target3D != null || _target2D != null);

    /// <summary>Finds the <see cref="IEntityViewListener"/>s of the view's scene, once per instance.</summary>
    public override void _Ready() {
      _listeners ??= FindListeners();
    }

    /// <summary>
    /// Subscribes <paramref name="handler"/> to the Quantum event <typeparamref name="T"/> of this view's game through
    /// <see cref="QuantumEvent"/>. The subscription is removed when the view deactivates, also when the node is not freed.
    /// </summary>
    /// <exception cref="InvalidOperationException">The view is not bound (call it from <see cref="OnActivate"/> on).</exception>
    public void SubscribeEvent<T>(DispatchableHandler<T> handler) where T : EventBase {
      CheckBound();
      _eventSubscriptions.Add(QuantumEvent.Subscribe(this, handler, GameFilter()));
    }

    /// <summary>
    /// Subscribes <paramref name="handler"/> to the Quantum callback <typeparamref name="T"/> of this view's game through
    /// <see cref="QuantumCallback"/>. The subscription is removed when the view deactivates, also when the node is not freed.
    /// </summary>
    /// <exception cref="InvalidOperationException">The view is not bound (call it from <see cref="OnActivate"/> on).</exception>
    public void SubscribeCallback<T>(DispatchableHandler<T> handler) where T : CallbackBase {
      CheckBound();
      _callbackSubscriptions.Add(QuantumCallback.Subscribe(this, handler, GameFilter()));
    }

    /// <summary>The view was bound to its entity; <paramref name="frame"/> is the frame the entity was found in.</summary>
    protected virtual void OnActivate(Frame frame) { }

    /// <summary>Called on every view update while the view is bound.</summary>
    protected virtual void OnUpdateView() { }

    /// <summary>The view is about to be freed, pooled or, with <see cref="ManualDisposal"/>, forgotten.</summary>
    protected virtual void OnDeactivate() { }

    /// <summary>The manager switched to another game; <see cref="Game"/> is already the new one.</summary>
    protected virtual void OnGameChanged() { }

    /// <summary>Binds the view and calls <see cref="OnActivate"/>, then each listener's.</summary>
    internal void Activate(EntityViewManager manager, Node instance, AssetGuid viewAsset, EntityViewBindBehaviour boundTo,
      QuantumGame game, EntityRef entity, Frame frame) {
      Manager = manager;
      Instance = instance;
      ViewAsset = viewAsset;
      BoundTo = boundTo;
      Game = game;
      EntityRef = entity;
      _listeners ??= FindListeners();
      ResetError();
      _teleportFramesSeen = false;
      var predicted = game.Frames.Predicted;
      ResolveTarget(predicted);
      if (Interpolate && predicted != null) {
        UpdateTransform(predicted, new EntityViewUpdateParameter { Alpha = 1, CulledAlpha = 1, Teleport = true });
      }

      try {
        OnActivate(frame);
      } catch (Exception e) {
        LogException(null, nameof(OnActivate), e);
      }
      foreach (var listener in _listeners) {
        try {
          listener.OnActivate(this, frame);
        } catch (Exception e) {
          LogException(listener, nameof(IEntityViewListener.OnActivate), e);
        }
      }
    }

    /// <summary>
    /// Moves the target (<see cref="UpdateTransform"/>) while <see cref="Interpolate"/> is on, then calls
    /// <see cref="OnUpdateView"/> and each listener's. Allocates nothing.
    /// </summary>
    internal void UpdateView(Frame predicted, in EntityViewUpdateParameter update) {
      if (Interpolate) {
        UpdateTransform(predicted, update);
      }
      try {
        OnUpdateView();
      } catch (Exception e) {
        LogException(null, nameof(OnUpdateView), e);
      }
      foreach (var listener in _listeners) {
        try {
          listener.OnUpdateView(this);
        } catch (Exception e) {
          LogException(listener, nameof(IEntityViewListener.OnUpdateView), e);
        }
      }
    }

    /// <summary>Switches to <paramref name="game"/>, then calls <see cref="OnGameChanged"/> and each listener's.</summary>
    internal void GameChanged(QuantumGame game) {
      Game = game;
      // Tick numbers and poses of the new game have nothing to do with the old one's; the manager drops its history.
      ResetError();
      _teleportFramesSeen = false;
      try {
        OnGameChanged();
      } catch (Exception e) {
        LogException(null, nameof(OnGameChanged), e);
      }
      foreach (var listener in _listeners) {
        try {
          listener.OnGameChanged(this);
        } catch (Exception e) {
          LogException(listener, nameof(IEntityViewListener.OnGameChanged), e);
        }
      }
    }

    /// <summary>
    /// Calls each listener's <c>OnDeactivate</c>, then <see cref="OnDeactivate"/> (Unity's order, <c>EV:742-752</c>),
    /// removes the subscriptions made with <see cref="SubscribeEvent{T}"/> and <see cref="SubscribeCallback{T}"/> and
    /// unbinds the view from its manager.
    /// </summary>
    internal void Deactivate() {
      foreach (var listener in _listeners) {
        try {
          listener.OnDeactivate(this);
        } catch (Exception e) {
          LogException(listener, nameof(IEntityViewListener.OnDeactivate), e);
        }
      }
      try {
        OnDeactivate();
      } catch (Exception e) {
        LogException(null, nameof(OnDeactivate), e);
      }
      foreach (var subscription in _eventSubscriptions) {
        QuantumEvent.Unsubscribe(subscription);
      }
      _eventSubscriptions.Clear();
      foreach (var subscription in _callbackSubscriptions) {
        QuantumCallback.Unsubscribe(subscription);
      }
      _callbackSubscriptions.Clear();
      Manager = null;
      _target3D = null;
      _target2D = null;
    }

    /// <summary>
    /// Moves the target to the entity's pose in <paramref name="predicted"/>, a port of Unity 3.1's
    /// <c>ExponentialDecay</c> mode (<c>c2dee6d5</c>: <c>UpdateFromTransform3D</c>, <c>DecayRenderPosition</c>,
    /// <c>DetectTeleports</c>). The pose is the previous predicted tick's from the manager's
    /// <see cref="EntityViewTransformHistory"/>, interpolated toward the newest at
    /// <see cref="EntityViewUpdateParameter.InterpolationFactor"/> (lerp for the position, slerp in 3D, the shortest
    /// angle in 2D), or the newest tick's when there is no previous one (spawn, just registered) or
    /// <see cref="EntityViewUpdateParameter.Teleport"/> is set. On top comes the misprediction error: what the target
    /// showed of the previous update's tick minus that tick's corrected version, booked once, then reduced by the factor
    /// <c>α</c> of <see cref="SmoothingFactor"/> on every update, <c>error *= 1 − α</c> (the rotation slerped to the
    /// identity). The target's current pose is never read. A spawned view writes the target's local pose, a bound view
    /// (<see cref="Instance"/> null) its global pose, keeping the global scale. The position and the rotation snap
    /// separately, without interpolation and dropping their error, on a teleport (<see cref="DetectTeleports"/>). An
    /// entity without the transform the target shows is left alone. Allocates nothing.
    /// </summary>
    internal void UpdateTransform(Frame predicted, in EntityViewUpdateParameter update) {
      if (_target3D != null) {
        if (predicted.TryGet(EntityRef, out Transform3D transform) && IsInstanceValid(_target3D)) {
          UpdateTransform3D(predicted, transform, update);
        }
      } else if (_target2D != null) {
        if (predicted.TryGet(EntityRef, out Transform2D transform) && IsInstanceValid(_target2D)) {
          UpdateTransform2D(predicted, transform, update);
        }
      }
    }

    void UpdateTransform3D(Frame predicted, in Transform3D transform, in EntityViewUpdateParameter update) {
      var tick = predicted.Number;
      DetectTeleports(tick, transform.PositionTeleportFrame, transform.RotationTeleportFrame, out var snapPosition, out var snapRotation);
      var history = BeginUpdate(update, out var correct);
      var current = GodotSpace.ToGodot(transform.Position);
      var currentRotation = UnitQuaternion(GodotSpace.ToGodot(transform.Rotation));
      var position = current;
      var rotation = currentRotation;
      if (!update.Teleport && history != null && history.TryGetPrevious(this, tick - 1, out var previous)) {
        position = GodotSpace.ToGodot(previous.Transform3D.Position).Lerp(current, update.InterpolationFactor);
        rotation = UnitQuaternion(GodotSpace.ToGodot(previous.Transform3D.Rotation)).Slerp(currentRotation, update.InterpolationFactor);
      }

      if (correct && _displayed.IsValid && history.TryGetCorrected(this, _displayed.Tick, out var corrected)) {
        var shown = _displayed.Transform3D;
        if (shown.Position != corrected.Transform3D.Position) {
          _errorPosition += GodotSpace.ToGodot(shown.Position) - GodotSpace.ToGodot(corrected.Transform3D.Position);
        }
        if (!SameRotation(shown.Rotation, corrected.Transform3D.Rotation)) {
          // The rotation that turns the corrected rotation into the shown one, applied after the error so far.
          var error = UnitQuaternion(GodotSpace.ToGodot(shown.Rotation)) * UnitQuaternion(GodotSpace.ToGodot(corrected.Transform3D.Rotation)).Inverse();
          _errorRotation = UnitQuaternion(_errorRotation * error);
        }
      }
      _displayed = new EntityViewTransformData { Transform3D = transform, Tick = tick, IsValid = true };

      if (snapPosition) {
        _errorPosition = Vector3.Zero;
        position = current;
      } else {
        position += _errorPosition;
      }
      if (snapRotation) {
        _errorRotation = Quaternion.Identity;
        rotation = currentRotation;
      } else {
        rotation = UnitQuaternion(_errorRotation * rotation);
      }

      if (Instance != null) {
        _target3D.Position = position;
        _target3D.Quaternion = rotation;
      } else {
        _target3D.GlobalTransform = new Godot.Transform3D(new Basis(rotation) * Basis.FromScale(_target3D.GlobalTransform.Basis.Scale), position);
      }

      if (_errorPosition != Vector3.Zero || _errorRotation != Quaternion.Identity) {
        var alpha = SmoothingFactor(predicted, update);
        _errorPosition *= 1 - alpha;
        _errorRotation = _errorRotation.Slerp(Quaternion.Identity, alpha);
      }
    }

    void UpdateTransform2D(Frame predicted, in Transform2D transform, in EntityViewUpdateParameter update) {
      var tick = predicted.Number;
      DetectTeleports(tick, transform.PositionTeleportFrame, transform.RotationTeleportFrame, out var snapPosition, out var snapRotation);
      var history = BeginUpdate(update, out var correct);
      var current = GodotSpace.ToGodot2D(transform.Position);
      var currentAngle = GodotSpace.ToGodotAngle2D(transform.Rotation);
      var position = current;
      var angle = currentAngle;
      if (!update.Teleport && history != null && history.TryGetPrevious(this, tick - 1, out var previous)) {
        position = GodotSpace.ToGodot2D(previous.Transform2D.Position).Lerp(current, update.InterpolationFactor);
        angle = Mathf.LerpAngle(GodotSpace.ToGodotAngle2D(previous.Transform2D.Rotation), currentAngle, update.InterpolationFactor);
      }

      if (correct && _displayed.IsValid && history.TryGetCorrected(this, _displayed.Tick, out var corrected)) {
        var shown = _displayed.Transform2D;
        if (shown.Position != corrected.Transform2D.Position) {
          _errorPosition2D += GodotSpace.ToGodot2D(shown.Position) - GodotSpace.ToGodot2D(corrected.Transform2D.Position);
        }
        if (shown.Rotation != corrected.Transform2D.Rotation) {
          var error = Mathf.AngleDifference(GodotSpace.ToGodotAngle2D(corrected.Transform2D.Rotation), GodotSpace.ToGodotAngle2D(shown.Rotation));
          _errorAngle = Mathf.Wrap(_errorAngle + error, -Mathf.Pi, Mathf.Pi);
        }
      }
      _displayed = new EntityViewTransformData { Transform2D = transform, Tick = tick, IsValid = true };

      if (snapPosition) {
        _errorPosition2D = Vector2.Zero;
        position = current;
      } else {
        position += _errorPosition2D;
      }
      if (snapRotation) {
        _errorAngle = 0;
        angle = currentAngle;
      } else {
        angle += _errorAngle;
      }

      if (Instance != null) {
        _target2D.Position = position;
        _target2D.Rotation = angle;
      } else {
        _target2D.GlobalPosition = position;
        _target2D.GlobalRotation = angle;
      }

      if (_errorPosition2D != Vector2.Zero || _errorAngle != 0) {
        var alpha = SmoothingFactor(predicted, update);
        _errorPosition2D *= 1 - alpha;
        _errorAngle *= 1 - alpha;
      }
    }

    /// <summary>
    /// The manager's history, or <see langword="null"/> while the view is not bound; <paramref name="correct"/> tells
    /// whether this update books mispredictions: the session predicts and the update is no teleport of all views.
    /// Otherwise the error and the shown tick are dropped (Unity's <c>UpdateUseTransformError</c>).
    /// </summary>
    EntityViewTransformHistory BeginUpdate(in EntityViewUpdateParameter update, out bool correct) {
      var history = Manager?.TransformHistory;
      correct = update.CorrectErrors && !update.Teleport && history != null;
      if (!correct) {
        ResetError();
      }
      return history;
    }

    /// <summary>
    /// Whether the position and the rotation snap, Unity's <c>DetectTeleports</c> (<c>6d8dc2f9</c>): their teleport
    /// frame is the shown <paramref name="tick"/>, so every update that shows that tick snaps instead of interpolating
    /// from the tick before the teleport, or it changed since the previous update: a teleport in an earlier tick
    /// simulated since then, also the first of two ticks of one frame, or a rollback that adds a teleport before the
    /// shown tick, or undoes one, snaps instead of sliding.
    /// </summary>
    void DetectTeleports(int tick, int positionTeleportFrame, int rotationTeleportFrame, out bool position, out bool rotation) {
      position = positionTeleportFrame == tick || (_teleportFramesSeen && positionTeleportFrame != _lastPositionTeleportFrame);
      rotation = rotationTeleportFrame == tick || (_teleportFramesSeen && rotationTeleportFrame != _lastRotationTeleportFrame);
      _lastPositionTeleportFrame = positionTeleportFrame;
      _lastRotationTeleportFrame = rotationTeleportFrame;
      _teleportFramesSeen = true;
    }

    /// <summary>Drops the misprediction error and the shown tick it would be measured against (Unity's <c>ResetVisualError</c>).</summary>
    void ResetError() {
      _errorPosition = Vector3.Zero;
      _errorRotation = Quaternion.Identity;
      _errorPosition2D = Vector2.Zero;
      _errorAngle = 0;
      _displayed = default;
    }

    /// <summary>
    /// The share of the misprediction error this update corrects (<c>EV:1029-1034</c>): with
    /// <see cref="EntityViewSmoothTimeMode.Auto"/> the manager's <see cref="EntityViewUpdateParameter.Alpha"/>, or
    /// <see cref="EntityViewUpdateParameter.CulledAlpha"/> while the entity is culled in <paramref name="predicted"/>;
    /// with <see cref="EntityViewSmoothTimeMode.Custom"/> the factor of <see cref="SmoothTime"/> for
    /// <see cref="EntityViewUpdateParameter.DeltaTime"/>.
    /// </summary>
    float SmoothingFactor(Frame predicted, in EntityViewUpdateParameter update) {
      if (SmoothTimeMode == EntityViewSmoothTimeMode.Custom) {
        return EntityViewManager.DecayAlpha(update.DeltaTime, SmoothTime);
      }
      return predicted.IsCulled(EntityRef) ? update.CulledAlpha : update.Alpha;
    }

    /// <summary>
    /// Shows or hides <see cref="Target"/>, a <see cref="Node3D"/> or a <see cref="CanvasItem"/>: the manager hides a
    /// bound view's target when its entity goes away and shows it when it binds the view. Another target is left alone.
    /// </summary>
    internal void SetTargetVisible(bool visible) {
      switch (Target == null || Target.IsEmpty ? null : GetNodeOrNull(Target)) {
        case Node3D node3D:
          node3D.Visible = visible;
          break;
        case CanvasItem canvasItem:
          canvasItem.Visible = visible;
          break;
      }
    }

    /// <summary>
    /// The first line of the error activation logs when the entity has a transform that <see cref="Target"/> cannot
    /// show while <see cref="Interpolate"/> is on.
    /// </summary>
    internal static string TargetMismatchMessage(string viewPath, EntityRef entity, NodePath target, string transform, string nodeType) {
      return $"QuantumEntityView {viewPath} ({entity}): the entity has a {transform}, but Target '{target}' is not a {nodeType}; the view does not move it. Point Target at a {nodeType}, or turn Interpolate off and move it in OnUpdateView.";
    }

    /// <summary>
    /// Resolves <see cref="Target"/> once per activation. While <see cref="Interpolate"/> is on, an entity whose
    /// transform the target cannot show is logged, and the target's physics interpolation is turned off: the view moves
    /// it inside <c>Service()</c>, in <c>_Process</c>, where Godot's physics interpolation would show it up to two
    /// physics ticks late (VT open point 3).
    /// </summary>
    void ResolveTarget(Frame predicted) {
      var target = Target == null || Target.IsEmpty ? null : GetNodeOrNull(Target);
      _target3D = target as Node3D;
      _target2D = target as Node2D;
      if (!Interpolate) {
        return;
      }
      if (predicted != null) {
        if (_target3D == null && predicted.Has<Transform3D>(EntityRef)) {
          Log.Error(TargetMismatchMessage(NodePathForLog(), EntityRef, Target, nameof(Transform3D), nameof(Node3D)));
        } else if (_target2D == null && predicted.Has<Transform2D>(EntityRef)) {
          Log.Error(TargetMismatchMessage(NodePathForLog(), EntityRef, Target, nameof(Transform2D), nameof(Node2D)));
        }
      }
      if (_target3D != null) {
        _target3D.PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
      } else if (_target2D != null) {
        _target2D.PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
      }
    }

    /// <summary>
    /// <paramref name="q"/> scaled to unit length, as Godot's slerp requires; fixed-point rounding leaves a converted
    /// quaternion slightly off. A zero quaternion (a <c>Transform3D</c> whose rotation was never set) is the identity.
    /// </summary>
    static Quaternion UnitQuaternion(Quaternion q) {
      var lengthSquared = q.LengthSquared();
      return lengthSquared > 0 ? q / Mathf.Sqrt(lengthSquared) : Quaternion.Identity;
    }

    /// <summary>Whether two fixed-point rotations are the same value, component by component; allocates nothing.</summary>
    static bool SameRotation(FPQuaternion a, FPQuaternion b) {
      return a.X == b.X && a.Y == b.Y && a.Z == b.Z && a.W == b.W;
    }

    /// <summary>
    /// The first line of the error a lifecycle call's exception logs: the view's path, its entity and the call, for
    /// a listener also its path from the view (or its type). The exception follows on the next lines.
    /// </summary>
    internal string ExceptionMessage(IEntityViewListener listener, string call) {
      var path = NodePathForLog();
      var source = listener == null ? "" : $"listener {(listener is Node node && IsInstanceValid(node) ? GetPathTo(node).ToString() : listener.GetType().Name)}.";
      return $"QuantumEntityView {path} ({EntityRef}): {source}{call} threw an exception; the other views go on.";
    }

    string NodePathForLog() {
      return IsInsideTree() ? GetPath().ToString() : Name.ToString();
    }

    void LogException(IEntityViewListener listener, string call, Exception e) {
      Log.Exception(ExceptionMessage(listener, call), e);
    }

    void CheckBound() {
      if (Manager == null) {
        throw new InvalidOperationException($"{Name}: subscribe from OnActivate on; the view is not bound to an entity, so the subscription would never be removed.");
      }
    }

    DispatchableFilter GameFilter() {
      return _gameFilter ??= game => game == Game;
    }

    /// <summary>
    /// The listeners of the view's entity, in tree order: its parent, the entity node (for a view that is a direct child
    /// of its scene's root, that root), and the node's descendants; the view itself and its descendants when it is the
    /// entity node (<see cref="IsEntityNode"/>) or a scene root without an <c>Owner</c>. The part under another
    /// <see cref="QuantumEntityView"/>, or under a node that has one as a direct child (another entity's node in a level
    /// or an entity prototype scene), belongs to that view, unless it is an ancestor of this one.
    /// </summary>
    IEntityViewListener[] FindListeners() {
      var listeners = new List<IEntityViewListener>();
      var root = Owner == null || IsEntityNode() ? this : GetParent();
      if (root != this && root is IEntityViewListener rootListener && root is not QuantumEntityView) {
        listeners.Add(rootListener);
      }
      Collect(root, listeners);
      return listeners.ToArray();
    }

    void Collect(Node node, List<IEntityViewListener> listeners) {
      for (int i = 0, count = node.GetChildCount(); i < count; ++i) {
        var child = node.GetChild(i);
        if (child is QuantumEntityView other) {
          if (other != this && !other.IsAncestorOf(this)) {
            continue;
          }
        } else if (IsOtherEntityNode(child)) {
          continue;
        } else if (child is IEntityViewListener listener) {
          listeners.Add(listener);
        }
        Collect(child, listeners);
      }
    }

    /// <summary>
    /// Whether the view is its entity's node: it has a <see cref="QuantumEntityPrototype"/> child (a scene as authored,
    /// editor play) or the export's <see cref="EntityNodeMeta"/> (an exported scene, whose prototype nodes are gone).
    /// </summary>
    bool IsEntityNode() {
      if (HasMeta(EntityNodeMeta)) {
        return true;
      }
      for (int i = 0, count = GetChildCount(); i < count; ++i) {
        if (GetChild(i) is QuantumEntityPrototype) {
          return true;
        }
      }
      return false;
    }

    /// <summary>Whether <paramref name="node"/> has a view as a direct child and is no ancestor of this view.</summary>
    bool IsOtherEntityNode(Node node) {
      if (node.IsAncestorOf(this)) {
        return false;
      }
      for (int i = 0, count = node.GetChildCount(); i < count; ++i) {
        if (node.GetChild(i) is QuantumEntityView) {
          return true;
        }
      }
      return false;
    }
  }
}
