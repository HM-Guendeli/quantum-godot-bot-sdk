#if TOOLS
namespace Quantum.Editor {
  using System.Collections.Generic;
  using System.Linq;
  using Godot;
  using Photon.Deterministic;
  using Quantum.Prototypes;
  using GDictionary = Godot.Collections.Dictionary;

  /// <summary>
  /// The 3D gizmo of an entity's physics (Godot's 3D gizmos attach to <c>Node3D</c>s, so it sits on the entity node, the
  /// <see cref="QuantumEntityPrototype"/>'s parent): wireframes of the collider (compound entries included), of the body's
  /// parametric inertia shape and a cross at the center of mass, in the entity node's local space, so the node's
  /// transform applies as to Godot's own collision shapes (the bake uses Unity's scaling rules, which agree for a
  /// uniform scale). With the entity node selected, handles edit the sphere radius, the box extents, the capsule radius
  /// and height, the shape's position offset and the center of mass (<see cref="PhysicsHandles3D"/>); a finished drag
  /// is one undo step on the prototype node's properties. The gizmo menu shows and hides the wireframes like Godot's.
  /// <para>
  /// Godot asks the gizmo plugins only when a <c>Node3D</c> enters the tree or has no gizmo. While attached
  /// (<see cref="Attach"/>), the plugin watches the edited scene for prototype nodes that join a <c>Node3D</c> without
  /// its gizmo (a node added in the editor, a reparent) and asks again, and redraws the old parent of one that leaves.
  /// The prototype node asks its parent to redraw when a physics value changes. Editor main thread.
  /// </para>
  /// </summary>
  [Tool]
  public partial class EntityPrototypeGizmoPlugin : EditorNode3DGizmoPlugin {
    const string ColliderMaterial = "quantum_collider";
    const string InertiaMaterial = "quantum_inertia";
    const string MassMaterial = "quantum_center_of_mass";
    const string HandleMaterial = "quantum_handles";

    /// <summary>The colors of the collider, the parametric inertia shape and the center of mass, after Unity's Quantum gizmos.</summary>
    internal static readonly Color ColliderColor = new Color(0.4f, 0.85f, 0.4f);
    internal static readonly Color InertiaColor = new Color(0.95f, 0.65f, 0.2f);
    internal static readonly Color MassColor = new Color(0.75f, 0.15f, 0.15f);

    /// <summary>The half size of the center of mass cross, in the entity node's local units.</summary>
    const float MassMark = 0.1f;

    public EntityPrototypeGizmoPlugin() {
      CreateMaterial(ColliderMaterial, ColliderColor);
      CreateMaterial(InertiaMaterial, InertiaColor);
      CreateMaterial(MassMaterial, MassColor, onTop: true);
      CreateHandleMaterial(HandleMaterial);
    }

    /// <summary>The prototype node of the entity node <paramref name="node"/>: its first <see cref="QuantumEntityPrototype"/> child, or null.</summary>
    internal static QuantumEntityPrototype Prototype(Node node) {
      for (int i = 0, count = node.GetChildCount(); i < count; ++i) {
        if (node.GetChild(i) is QuantumEntityPrototype prototype) {
          return prototype;
        }
      }
      return null;
    }

    /// <summary>Starts watching <paramref name="tree"/> for prototype nodes that join or leave a <c>Node3D</c>.</summary>
    internal void Attach(SceneTree tree) {
      tree.Connect(SceneTree.SignalName.NodeAdded, new Callable(this, MethodName.OnNodeAdded));
      tree.Connect(SceneTree.SignalName.NodeRemoved, new Callable(this, MethodName.OnNodeRemoved));
    }

    /// <summary>Stops what <see cref="Attach"/> started.</summary>
    internal void Detach(SceneTree tree) {
      tree.Disconnect(SceneTree.SignalName.NodeAdded, new Callable(this, MethodName.OnNodeAdded));
      tree.Disconnect(SceneTree.SignalName.NodeRemoved, new Callable(this, MethodName.OnNodeRemoved));
    }

    public override string _GetGizmoName() => "Quantum Entity Physics";

    public override bool _HasGizmo(Node3D forNode3D) => Prototype(forNode3D) != null;

    public override void _Redraw(EditorNode3DGizmo gizmo) {
      gizmo.Clear();
      if (Prototype(gizmo.GetNode3D()) is not { PhysicsCollider3D: { } collider } prototype) {
        return;
      }
      var lines = new List<Vector3>();
      ShapeOutline3D.Append(collider.ShapeConfig, lines);
      Add(gizmo, lines, ColliderMaterial);
      if (!collider.IsTrigger && prototype.PhysicsBody3D is { } body) {
        if (body.InertiaMode == PhysicsBodyInertiaMode.ParametricShape) {
          ShapeOutline3D.Append(body.ParametricInertiaShape, lines);
          Add(gizmo, lines, InertiaMaterial);
        }
        var mass = GodotSpace.ToGodot(body.CenterOfMass);
        foreach (var axis in new[] { Vector3.Right, Vector3.Up, Vector3.Back }) {
          lines.Add(mass - axis * MassMark);
          lines.Add(mass + axis * MassMark);
        }
        Add(gizmo, lines, MassMaterial);
      }
      var handles = PhysicsHandles3D.Handles(prototype);
      if (handles.Count > 0) {
        gizmo.AddHandles(handles.Select(h => h.Position).ToArray(), GetMaterial(HandleMaterial, gizmo), handles.Select(h => h.Id).ToArray());
      }
    }

    public override string _GetHandleName(EditorNode3DGizmo gizmo, int handleId, bool secondary) => PhysicsHandles3D.Name(handleId);

    /// <summary>The values the handle writes, by property name: what a cancelled drag restores and the undo step sets back.</summary>
    public override Variant _GetHandleValue(EditorNode3DGizmo gizmo, int handleId, bool secondary) {
      var values = new GDictionary();
      if (Prototype(gizmo.GetNode3D()) is { } prototype) {
        foreach (var name in PhysicsHandles3D.Properties(handleId)) {
          values[name] = prototype.Get(name);
        }
      }
      return values;
    }

    public override void _SetHandle(EditorNode3DGizmo gizmo, int handleId, bool secondary, Camera3D camera, Vector2 screenPos) {
      var node = gizmo.GetNode3D();
      if (Prototype(node) is not { } prototype) {
        return;
      }
      var transform = node.GlobalTransform;
      if (Mathf.Abs(transform.Basis.Determinant()) < 1e-12f) {
        return; // a zero scale: the node has no local space to drag in
      }
      var toLocal = transform.AffineInverse();
      var origin = toLocal * camera.ProjectRayOrigin(screenPos);
      var direction = toLocal.Basis * camera.ProjectRayNormal(screenPos);
      var viewNormal = transform.Basis.Transposed() * camera.GlobalBasis.Z;
      foreach (var (name, raw) in PhysicsHandles3D.Drag(prototype, handleId, origin, direction, viewNormal)) {
        prototype.Set(name, raw);
      }
    }

    public override void _CommitHandle(EditorNode3DGizmo gizmo, int handleId, bool secondary, Variant restore, bool cancel) {
      if (Prototype(gizmo.GetNode3D()) is { } prototype) {
        CommitHandle(prototype, PhysicsHandles3D.Name(handleId), restore.AsGodotDictionary(), cancel);
      }
    }

    /// <summary>
    /// Ends a handle drag on <paramref name="prototype"/>: a cancelled one sets the <paramref name="restore"/> values
    /// back, a finished one becomes one undo step from them to the values now set. Shared with the 2D handles.
    /// </summary>
    internal static void CommitHandle(QuantumEntityPrototype prototype, string handle, GDictionary restore, bool cancel) {
      if (cancel) {
        foreach (var (name, value) in restore) {
          prototype.Set(name.AsStringName(), value);
        }
        return;
      }
      var undo = EditorInterface.Singleton.GetEditorUndoRedo();
      undo.CreateAction($"Change {handle}");
      foreach (var (name, value) in restore) {
        var property = name.AsStringName();
        undo.AddDoProperty(prototype, property, prototype.Get(property));
        undo.AddUndoProperty(prototype, property, value);
      }
      undo.CommitAction();
    }

    void Add(EditorNode3DGizmo gizmo, List<Vector3> lines, string material) {
      if (lines.Count > 0) {
        gizmo.AddLines(lines.ToArray(), GetMaterial(material, gizmo));
        lines.Clear();
      }
    }

    /// <summary>A node joined the tree: when it is a prototype node under a <c>Node3D</c>, that node gets this gizmo once the frame's pending gizmo requests ran.</summary>
    void OnNodeAdded(Node node) {
      if (node is QuantumEntityPrototype && node.GetParent() is Node3D parent) {
        Callable.From(() => EnsureGizmo(parent)).CallDeferred();
      }
    }

    /// <summary>A node leaves the tree: when it is a prototype node under a <c>Node3D</c>, that node redraws without it.</summary>
    void OnNodeRemoved(Node node) {
      if (node is QuantumEntityPrototype && node.GetParent() is Node3D parent) {
        Callable.From(() => {
          if (IsInstanceValid(parent) && parent.IsInsideTree()) {
            parent.UpdateGizmos();
          }
        }).CallDeferred();
      }
    }

    /// <summary>
    /// Gives <paramref name="node"/> this plugin's gizmo when it has none of it: Godot asks the plugins again only for a
    /// node without gizmos, so a node with other gizmos has them cleared, and every plugin is asked again.
    /// </summary>
    void EnsureGizmo(Node3D node) {
      if (!IsInstanceValid(node) || !node.IsInsideTree() || Prototype(node) == null) {
        return;
      }
      var gizmos = node.GetGizmos();
      if (gizmos.Any(g => g is EditorNode3DGizmo own && own.GetPlugin() == this)) {
        node.UpdateGizmos();
        return;
      }
      if (gizmos.Count > 0) {
        node.ClearGizmos();
      }
      node.UpdateGizmos();
    }
  }
}
#endif
