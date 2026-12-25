namespace Quantum {
  using System.Collections.Generic;
  using System.Linq;
  using Godot;

  /// <summary>
  /// The view of one ragdoll limb entity that drives one bone of a <see cref="Skeleton3D"/>, the counterpart of Unity's
  /// <c>QuantumRagdollLimbView</c>. A ragdoll is an entity prototype scene whose nested members are the limbs (each with a physics
  /// collider, a body and a joint to its parent limb); each limb's entity node gets this view instead of a plain
  /// <see cref="QuantumEntityView"/>, and binds by index through the root's view like any nested member. The view moves
  /// its <see cref="QuantumEntityView.Target"/>, the limb node, to the limb entity's pose (interpolation, culling,
  /// teleports and rollbacks are the base view's), and the skeleton's <see cref="RagdollLimbModifier"/> then writes
  /// <see cref="Bone"/>'s pose from the limb node and <see cref="BoneOffset"/>, parent bones first, after every
  /// <c>_Process</c> of the frame. While the view is unbound the bone keeps its animated pose.
  /// <para>
  /// A script derived from this class that overrides <see cref="OnActivate"/> or <see cref="OnDeactivate"/> calls the
  /// base method. A tool script, for the inspector button that places the limb nodes (<see cref="PlaceLimbsAtBones"/>);
  /// in the editor its <c>_Ready</c> only finds the listeners. Main thread.
  /// </para>
  /// </summary>
  [Tool, GlobalClass, Icon("res://addons/quantum/Runtime/Views/QuantumRagdollLimbView.svg")]
  public partial class QuantumRagdollLimbView : QuantumEntityView {
    RagdollLimbModifier _modifier;
    Node3D _limbNode;
    Skeleton3D _skeleton;
    int _bone = -1;

    /// <summary>
    /// The skeleton whose <see cref="Bone"/> this limb drives, usually the one of the ragdoll's model inside the same
    /// scene. The limb node must not move with that skeleton's bones (no <c>BoneAttachment3D</c> of it above it).
    /// In the editor a change refreshes the inspector's bone list.
    /// </summary>
    [Export]
    public Skeleton3D Skeleton {
      get => _skeleton;
      set {
        _skeleton = value;
        if (Engine.IsEditorHint()) {
          NotifyPropertyListChanged();
        }
      }
    }

    /// <summary>
    /// The name of the bone this limb drives. Bones without a limb keep their animated pose relative to their parent
    /// bone, so they follow the nearest limb above them. The inspector lists the bones of <see cref="Skeleton"/>, as
    /// <c>BoneAttachment3D</c> does.
    /// </summary>
    [Export] public string Bone = "";

    /// <summary>
    /// The bone's pose in the limb node's space: the bone is placed at the limb node's global pose times this offset.
    /// "Place Limbs at Bones" sets it; place the limbs again after changing the skeleton.
    /// </summary>
    [Export] public Godot.Transform3D BoneOffset = Godot.Transform3D.Identity;

    /// <summary>The bone's depth in its skeleton (0 for a root bone) while the limb is registered; parents are written first.</summary>
    internal int BoneDepth { get; private set; }

    /// <summary>Gives <see cref="Bone"/> the bone names of <see cref="Skeleton"/> as an enum hint, the inspector's dropdown.</summary>
    public override void _ValidateProperty(Godot.Collections.Dictionary property) {
      if (property["name"].AsStringName() != PropertyName.Bone || _skeleton == null || !IsInstanceValid(_skeleton)) {
        return;
      }
      var names = new string[_skeleton.GetBoneCount()];
      for (var i = 0; i < names.Length; ++i) {
        names[i] = _skeleton.GetBoneName(i);
      }
      property["hint"] = (int)PropertyHint.Enum;
      property["hint_string"] = string.Join(",", names);
    }

#if TOOLS
    /// <summary>
    /// Places the node of every limb view of the edited scene that drives this view's <see cref="Skeleton"/> at its
    /// bone's rest pose and stores each <see cref="BoneOffset"/>, as one undoable action, so the bake reads the rest pose
    /// as the limb entity's transform. Move colliders with their shape offsets afterwards, not the limb nodes.
    /// </summary>
    [ExportToolButton("Place Limbs at Bones")] public Callable PlaceLimbsAtBonesButton => Callable.From(PlaceLimbsAtBones);

    void PlaceLimbsAtBones() {
      var errors = new List<string>();
      var placements = RestPlacements(EditorInterface.Singleton.GetEditedSceneRoot() ?? this, Skeleton, errors);
      foreach (var error in errors) {
        GD.PushError(error);
      }
      if (placements.Count == 0) {
        return;
      }
      var before = new Godot.Transform3D[placements.Count];
      var offsets = new Godot.Transform3D[placements.Count];
      for (var i = 0; i < placements.Count; ++i) {
        before[i] = placements[i].Node.Transform;
        offsets[i] = placements[i].View.BoneOffset;
      }
      Place(placements);
      // Local transforms and offsets restore in any order, also for limb nodes nested in each other.
      var undo = EditorInterface.Singleton.GetEditorUndoRedo();
      undo.CreateAction("Place Ragdoll Limbs at Bones");
      for (var i = 0; i < placements.Count; ++i) {
        var (view, node, _, _) = placements[i];
        undo.AddDoProperty(node, Node3D.PropertyName.Transform, node.Transform);
        undo.AddUndoProperty(node, Node3D.PropertyName.Transform, before[i]);
        undo.AddDoProperty(view, PropertyName.BoneOffset, view.BoneOffset);
        undo.AddUndoProperty(view, PropertyName.BoneOffset, offsets[i]);
      }
      undo.CommitAction(false);
    }
#endif

    /// <summary>
    /// The rest placements of the limb views under <paramref name="root"/> that drive <paramref name="skeleton"/>
    /// (both inside the tree), ancestors first: each limb node's global pose at its bone's global rest pose, rotation and
    /// origin, with the node's global scale kept, and the <see cref="BoneOffset"/> that puts the bone back on its rest
    /// pose from there. A limb without a <see cref="Node3D"/> target or with an unknown bone adds a line to
    /// <paramref name="errors"/> and is left out.
    /// </summary>
    internal static List<(QuantumRagdollLimbView View, Node3D Node, Godot.Transform3D Global, Godot.Transform3D Offset)> RestPlacements(
      Node root, Skeleton3D skeleton, List<string> errors) {
      var placements = new List<(QuantumRagdollLimbView, Node3D, Godot.Transform3D, Godot.Transform3D)>();
      if (skeleton == null) {
        errors.Add("QuantumRagdollLimbView: no Skeleton is set; set it on the limb views, then place them again.");
        return placements;
      }
      var views = new List<QuantumRagdollLimbView>();
      Collect(root, skeleton, views);
      foreach (var view in views) {
        var node = view.Target == null || view.Target.IsEmpty ? null : view.GetNodeOrNull(view.Target) as Node3D;
        var bone = skeleton.FindBone(view.Bone);
        if (node == null || bone < 0) {
          errors.Add(SetupMessage(view.GetPath().ToString(), node == null ? NoNodeProblem(view.Target) : UnknownBoneProblem(view.Bone, skeleton)));
          continue;
        }
        var rest = skeleton.GlobalTransform * skeleton.GetBoneGlobalRest(bone);
        var global = new Godot.Transform3D(new Basis(rest.Basis.GetRotationQuaternion()) * Basis.FromScale(node.GlobalTransform.Basis.Scale), rest.Origin);
        placements.Add((view, node, global, global.AffineInverse() * rest));
      }
      // Stable: equally deep limb nodes keep their tree order.
      return placements.OrderBy(p => p.Item2.GetPath().GetNameCount()).ToList();
    }

    /// <summary>Moves each limb node to its placement and sets its offset, in the given order (ancestors first).</summary>
    internal static void Place(List<(QuantumRagdollLimbView View, Node3D Node, Godot.Transform3D Global, Godot.Transform3D Offset)> placements) {
      foreach (var (view, node, global, offset) in placements) {
        node.GlobalTransform = global;
        view.BoneOffset = offset;
      }
    }

    /// <summary>
    /// Finds <see cref="Bone"/> on <see cref="Skeleton"/> and registers the limb with the skeleton's modifier. A limb
    /// that cannot drive its bone is logged and stays unregistered.
    /// </summary>
    protected override void OnActivate(Frame frame) {
      _limbNode = Target3D;
      string problem = null;
      if (_limbNode == null) {
        problem = NoNodeProblem(Target);
      } else if (Skeleton == null || !IsInstanceValid(Skeleton)) {
        problem = "no Skeleton is set";
      } else if ((_bone = Skeleton.FindBone(Bone)) < 0) {
        problem = UnknownBoneProblem(Bone, Skeleton);
      }
      if (problem != null) {
        Log.Error(SetupMessage(IsInsideTree() ? GetPath().ToString() : Name.ToString(), problem));
        _limbNode = null;
        return;
      }
      var depth = 0;
      for (var parent = Skeleton.GetBoneParent(_bone); parent >= 0; parent = Skeleton.GetBoneParent(parent)) {
        ++depth;
      }
      BoneDepth = depth;
      _modifier = RagdollLimbModifier.Of(Skeleton);
      _modifier.Add(this);
    }

    /// <summary>Unregisters the limb: its bone goes back to its animated pose.</summary>
    protected override void OnDeactivate() {
      if (_modifier != null && IsInstanceValid(_modifier)) {
        _modifier.Remove(this);
      }
      _modifier = null;
      _limbNode = null;
      _bone = -1;
    }

    /// <summary>
    /// Writes the bone's skeleton-space pose: the limb node's global pose times <see cref="BoneOffset"/>, through
    /// <paramref name="toSkeleton"/>, the inverse of the skeleton's global transform. Returns false once the limb node
    /// is gone. Called by the modifier, parents first.
    /// </summary>
    internal bool WriteBone(Skeleton3D skeleton, Godot.Transform3D toSkeleton) {
      if (_limbNode == null || !IsInstanceValid(_limbNode)) {
        return false;
      }
      skeleton.SetBoneGlobalPose(_bone, toSkeleton * _limbNode.GlobalTransform * BoneOffset);
      return true;
    }

    /// <summary>The error line of a limb view at <paramref name="viewPath"/> that cannot drive its bone.</summary>
    internal static string SetupMessage(string viewPath, string problem) {
      return $"QuantumRagdollLimbView {viewPath}: {problem}; the limb drives no bone.";
    }

    static string NoNodeProblem(NodePath target) => $"Target '{target}' is not a Node3D (the limb node)";

    static string UnknownBoneProblem(string bone, Skeleton3D skeleton) => $"the skeleton '{skeleton.Name}' has no bone '{bone}'";

    static void Collect(Node node, Skeleton3D skeleton, List<QuantumRagdollLimbView> views) {
      if (node is QuantumRagdollLimbView view && view.Skeleton == skeleton) {
        views.Add(view);
      }
      for (int i = 0, count = node.GetChildCount(); i < count; ++i) {
        Collect(node.GetChild(i), skeleton, views);
      }
    }
  }
}
