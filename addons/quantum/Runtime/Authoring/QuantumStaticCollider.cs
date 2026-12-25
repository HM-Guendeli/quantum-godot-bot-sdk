namespace Quantum {
  using System.Collections.Generic;
  using Godot;

  /// <summary>
  /// Marks its parent, a <c>StaticBody2D/3D</c> or <c>Area2D/3D</c>, as a Quantum static and holds Unity's static
  /// collider settings for it (<c>QuantumStaticColliderSettings</c>, DEC-148): the bake copies <see cref="MutableMode"/>,
  /// <see cref="PhysicsMaterial"/> and <see cref="UserAsset"/> into each static the body's shapes bake into. With the
  /// level's <see cref="QuantumMap.StaticBakeMode"/> at <see cref="QuantumStaticBakeMode.MarkedOnly"/> only marked bodies
  /// bake; at <see cref="QuantumStaticBakeMode.All"/> every body bakes and unmarked ones keep Quantum's defaults.
  /// <c>Trigger</c> is not a setting: an <c>Area</c> bakes triggers, a <c>StaticBody</c> solids.
  /// <para>
  /// For a toggleable static the marker is also the link to the scene (DEC-148): the bake records which collider indices
  /// its body's statics have, and the level's <see cref="QuantumMap"/> follows their enabled state in the predicted
  /// frame (<see cref="QuantumMap.IsStaticEnabled"/>). The marker emits <see cref="EnabledChanged"/> on each change
  /// and, with <see cref="ToggleVisual"/> on, shows its <see cref="Visual"/> while the static is enabled and hides it
  /// while it is disabled. It stays in exported scenes.
  /// </para>
  /// <para>
  /// A marker whose parent is no static body (an <c>AnimatableBody</c> included), one on or under an entity node, a
  /// second marker under one body and a toggled visual that is no <c>Node3D</c> or <c>CanvasItem</c> are faults
  /// (<see cref="Faults"/>): configuration warnings in the editor, bake errors in a level. Main thread only.
  /// </para>
  /// </summary>
  [Tool, GlobalClass]
  public partial class QuantumStaticCollider : Node {
    /// <summary>
    /// <c>StaticColliderData.MutableMode</c>: <c>Immutable</c> (the default), or toggleable at runtime with
    /// <c>SetStaticColliderEnabled</c>, enabled or disabled when the map loads.
    /// </summary>
    [Export]
    public PhysicsCommon.StaticColliderMutableMode MutableMode { get; set; } = PhysicsCommon.StaticColliderMutableMode.Immutable;

    /// <summary>The GUID of the statics' <see cref="Quantum.PhysicsMaterial"/>; none uses the simulation config's default material.</summary>
    [Export(PropertyHint.None, AssetPropertyCodec.AssetRefHintPrefix + "Quantum.PhysicsMaterial")]
    public long PhysicsMaterial { get; set; }

    /// <summary>The GUID of <c>StaticColliderData.Asset</c>: an optional asset the simulation reads from the static's data.</summary>
    [Export(PropertyHint.None, AssetPropertyCodec.AssetRefHintPrefix + "Quantum.AssetObject")]
    public long UserAsset { get; set; }

    /// <summary>
    /// Whether a toggleable static shows <see cref="Visual"/> while it is enabled and hides it while it is disabled, in
    /// the predicted frame. Off: the visual is left alone; <see cref="EnabledChanged"/> is emitted either way.
    /// </summary>
    [Export]
    public bool ToggleVisual { get; set; }

    /// <summary>The <c>Node3D</c> or <c>CanvasItem</c> that <see cref="ToggleVisual"/> shows and hides; empty means the body.</summary>
    [Export(PropertyHint.NodePathValidTypes, "Node3D,CanvasItem")]
    public NodePath Visual { get; set; } = new();

    /// <summary>
    /// Emitted when the static's enabled state in the predicted frame changes, after the visual was shown or hidden:
    /// with <see langword="true"/> when any of the body's statics is enabled again, <see langword="false"/> when all
    /// are disabled. The state starts at <see cref="MutableMode"/>'s, so a static that starts disabled emits nothing
    /// until it is enabled; a misprediction emits twice (the change, then its revert). Toggleable statics only.
    /// </summary>
    [Signal] public delegate void EnabledChangedEventHandler(bool enabled);

    /// <summary>Whether the static starts enabled: every mutable mode but <c>ToggleableStartOff</c>.</summary>
    internal bool StartsEnabled => MutableMode != PhysicsCommon.StaticColliderMutableMode.ToggleableStartOff;

    /// <summary>Whether <see cref="Visual"/> is empty (or null), which means the body.</summary>
    bool VisualIsBody => Visual == null || Visual.IsEmpty;

    /// <summary>The node <see cref="Visual"/> reaches (the parent when empty) if it is a <c>Node3D</c> or <c>CanvasItem</c>, else null.</summary>
    internal Node VisualNode() {
      var node = VisualIsBody ? GetParent() : GetNodeOrNull(Visual);
      return node is Node3D or CanvasItem ? node : null;
    }

    /// <summary>The first marker child of <paramref name="body"/>, the one whose settings the body bakes with, or null.</summary>
    internal static QuantumStaticCollider Of(Node body) {
      for (int i = 0, count = body.GetChildCount(); i < count; ++i) {
        if (body.GetChild(i) is QuantumStaticCollider marker) {
          return marker;
        }
      }
      return null;
    }

    /// <summary>Whether <paramref name="node"/> bakes into statics: a <c>StaticBody2D/3D</c> or <c>Area2D/3D</c>, but no <c>AnimatableBody</c>.</summary>
    internal static bool IsStaticBody(Node node) {
      return node is StaticBody3D or Area3D or StaticBody2D or Area2D && node is not (AnimatableBody3D or AnimatableBody2D);
    }

    public override string[] _GetConfigurationWarnings() {
      return Faults().ToArray();
    }

    /// <summary>
    /// What keeps the marker from applying, as complete sentences: a parent that is no static body
    /// (<see cref="IsStaticBody"/>), a parent or ancestor that is an entity node, a marker before this one under the same
    /// body, a toggled <see cref="Visual"/> that reaches no <c>Node3D</c> or <c>CanvasItem</c>. Empty for a marker that
    /// applies. The configuration warnings, and in a level the bake errors.
    /// </summary>
    internal List<string> Faults() {
      var faults = new List<string>();
      var parent = GetParent();
      if (parent is AnimatableBody3D or AnimatableBody2D) {
        faults.Add($"The parent is an {parent.GetClass()}, which code moves, so it bakes no statics. Put the marker under a StaticBody or Area, or remove it.");
      } else if (parent == null || !IsStaticBody(parent)) {
        faults.Add("The parent is no StaticBody2D, StaticBody3D, Area2D or Area3D, so it bakes no statics. Put the marker under the body it marks.");
      } else if (Of(parent) != this) {
        faults.Add("Another QuantumStaticCollider comes before this one under the same body; a body has one marker. Remove this one.");
      }
      for (var node = parent; node != null; node = node.GetParent()) {
        if (QuantumEntityPrototype.IsEntityNode(node)) {
          faults.Add($"The marker is on or under the entity node '{node.Name}', whose bodies move with the entity and are no statics. Remove the marker, or move the body out of the entity.");
          break;
        }
      }
      if (ToggleVisual && MutableMode != PhysicsCommon.StaticColliderMutableMode.Immutable && !VisualIsBody && VisualNode() == null) {
        faults.Add($"The Visual '{Visual}' reaches no Node3D or CanvasItem, so nothing is shown or hidden. Pick the visual, or leave Visual empty for the body.");
      }
      return faults;
    }
  }
}
