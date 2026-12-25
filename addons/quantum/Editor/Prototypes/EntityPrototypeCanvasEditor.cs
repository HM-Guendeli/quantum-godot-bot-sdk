#if TOOLS
namespace Quantum.Editor {
  using System.Collections.Generic;
  using Godot;
  using Quantum.Prototypes;
  using GDictionary = Godot.Collections.Dictionary;

  /// <summary>
  /// The 2D counterpart of <see cref="EntityPrototypeGizmoPlugin"/> (Godot has no 2D gizmos, so the editor plugin
  /// forwards its 2D viewport here): the colliders, parametric inertia shapes and centers of mass of every prototype node
  /// under a <c>Node2D</c> in the edited scene are drawn over the viewport, in their entity node's local space (the
  /// node's transform applies, as to Godot's own collision shapes; Quantum lengths times the pixels per unit, y down).
  /// With an entity node selected, handles edit the circle radius, the box extents, the capsule size, the edge extent,
  /// the shape's position offset and the center of mass (<see cref="PhysicsHandles2D"/>); a finished drag is one undo
  /// step on the prototype node's properties, Escape or the right mouse button cancels it. Every undo history change
  /// redraws the viewport, so inspector edits show at once. Editor main thread.
  /// </summary>
  [Tool]
  public partial class EntityPrototypeCanvasEditor : RefCounted {
    /// <summary>How close to a handle, in viewport pixels, a click picks it.</summary>
    const float PickDistance = 8;

    const float HandleRadius = 5;

    /// <summary>The half size of the center of mass cross, in viewport pixels.</summary>
    const float MassMark = 6;

    EditorPlugin _plugin;

    /// <summary>The selected entity node whose handles are shown, or null.</summary>
    Node2D _entity;

    /// <summary>The handle being dragged, or -1.</summary>
    int _drag = -1;

    /// <summary>The values the dragged handle writes, as they were before the drag.</summary>
    GDictionary _restore;

    /// <summary>Starts redrawing <paramref name="plugin"/>'s 2D overlay on every undo history change.</summary>
    internal void Attach(EditorPlugin plugin) {
      _plugin = plugin;
      EditorInterface.Singleton.GetEditorUndoRedo().Connect(EditorUndoRedoManager.SignalName.VersionChanged,
        new Callable(plugin, EditorPlugin.MethodName.UpdateOverlays));
    }

    /// <summary>Stops what <see cref="Attach"/> started.</summary>
    internal void Detach() {
      EditorInterface.Singleton.GetEditorUndoRedo().Disconnect(EditorUndoRedoManager.SignalName.VersionChanged,
        new Callable(_plugin, EditorPlugin.MethodName.UpdateOverlays));
      _plugin = null;
      _entity = null;
    }

    /// <summary>Whether <paramref name="selected"/> is an entity node in 2D, a <c>Node2D</c> with a prototype node.</summary>
    internal bool Handles(GodotObject selected) {
      return selected is Node2D node && EntityPrototypeGizmoPlugin.Prototype(node) != null;
    }

    /// <summary>Shows the handles of <paramref name="selected"/>, or none for null; a running drag is cancelled.</summary>
    internal void Edit(GodotObject selected) {
      if (_drag >= 0 && _entity != null && IsInstanceValid(_entity) && EntityPrototypeGizmoPlugin.Prototype(_entity) is { } prototype) {
        EntityPrototypeGizmoPlugin.CommitHandle(prototype, PhysicsHandles2D.Name(_drag), _restore, cancel: true);
      }
      _drag = -1;
      _restore = null;
      _entity = selected as Node2D;
    }

    /// <summary>Draws the physics of every prototype node under a <c>Node2D</c> in the edited scene.</summary>
    internal void Draw(Control overlay) {
      var lines = new List<Vector2>();
      foreach (var node in overlay.GetTree().GetNodesInGroup(QuantumEntityPrototype.EditorGroup)) {
        if (node is QuantumEntityPrototype { PhysicsCollider2D: { } collider } prototype && prototype.GetParent() is Node2D entity) {
          Draw(overlay, entity, prototype, collider, lines);
        }
      }
    }

    /// <summary>Draws the handles of the selected entity node.</summary>
    internal void DrawHandles(Control overlay) {
      if (Selected() is not { } prototype) {
        return;
      }
      var toScreen = ToScreen(_entity);
      foreach (var (id, position) in PhysicsHandles2D.Handles(prototype)) {
        var point = toScreen * ToLocal(position);
        overlay.DrawCircle(point, HandleRadius, id == _drag ? Colors.White : EntityPrototypeGizmoPlugin.ColliderColor);
        overlay.DrawArc(point, HandleRadius, 0, Mathf.Tau, 16, Colors.Black, 1);
      }
    }

    /// <summary>Picks, drags, commits and cancels the selected entity node's handles; true when the event was used.</summary>
    internal bool Input(InputEvent @event) {
      if (Selected() is not { } prototype) {
        return false;
      }
      switch (@event) {
        case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } press when _drag < 0:
          var toScreen = ToScreen(_entity);
          foreach (var (id, position) in PhysicsHandles2D.Handles(prototype)) {
            if ((toScreen * ToLocal(position)).DistanceTo(press.Position) <= PickDistance) {
              _drag = id;
              _restore = new GDictionary();
              foreach (var name in PhysicsHandles2D.Properties(id)) {
                _restore[name] = prototype.Get(name);
              }
              return true;
            }
          }
          return false;
        case InputEventMouseMotion motion when _drag >= 0:
          var local = ToScreen(_entity).AffineInverse() * motion.Position;
          foreach (var (name, raw) in PhysicsHandles2D.Drag(prototype, _drag, FromLocal(local))) {
            prototype.Set(name, raw);
          }
          _plugin?.UpdateOverlays();
          return true;
        case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } when _drag >= 0:
          End(prototype, cancel: false);
          return true;
        case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } when _drag >= 0:
          End(prototype, cancel: true);
          return true;
        case InputEventKey { Keycode: Key.Escape, Pressed: true } when _drag >= 0:
          End(prototype, cancel: true);
          return true;
        default:
          return false;
      }
    }

    void End(QuantumEntityPrototype prototype, bool cancel) {
      var name = PhysicsHandles2D.Name(_drag);
      var restore = _restore;
      _drag = -1;
      _restore = null;
      EntityPrototypeGizmoPlugin.CommitHandle(prototype, name, restore, cancel);
      _plugin?.UpdateOverlays();
    }

    /// <summary>The prototype node of the selected entity node while it is in the tree, or null.</summary>
    QuantumEntityPrototype Selected() {
      if (_entity == null || !IsInstanceValid(_entity) || !_entity.IsInsideTree()) {
        return null;
      }
      return EntityPrototypeGizmoPlugin.Prototype(_entity);
    }

    static void Draw(Control overlay, Node2D entity, QuantumEntityPrototype prototype, PhysicsCollider2DPrototype collider, List<Vector2> lines) {
      var toScreen = ToScreen(entity);
      ShapeOutline2D.Append(collider.ShapeConfig, lines);
      Stroke(overlay, toScreen, lines, EntityPrototypeGizmoPlugin.ColliderColor);
      if (collider.IsTrigger || prototype.PhysicsBody2D is not { } body) {
        return;
      }
      if (body.InertiaMode == PhysicsBodyInertiaMode.ParametricShape) {
        ShapeOutline2D.Append(body.ParametricInertiaShape, lines);
        Stroke(overlay, toScreen, lines, EntityPrototypeGizmoPlugin.InertiaColor);
      }
      var mass = toScreen * ToLocal(PhysicsHandles2D.ToVector(body.CenterOfMass));
      overlay.DrawLine(mass - new Vector2(MassMark, 0), mass + new Vector2(MassMark, 0), EntityPrototypeGizmoPlugin.MassColor, 2);
      overlay.DrawLine(mass - new Vector2(0, MassMark), mass + new Vector2(0, MassMark), EntityPrototypeGizmoPlugin.MassColor, 2);
    }

    static void Stroke(Control overlay, Transform2D toScreen, List<Vector2> lines, Color color) {
      if (lines.Count == 0) {
        return;
      }
      var points = new Vector2[lines.Count];
      for (var i = 0; i < points.Length; ++i) {
        points[i] = toScreen * ToLocal(lines[i]);
      }
      overlay.DrawMultiline(points, color, 1);
      lines.Clear();
    }

    /// <summary>From the entity node's local space (pixels, y down) to the 2D viewport's pixels.</summary>
    static Transform2D ToScreen(Node2D entity) {
      return entity.GetViewportTransform() * entity.GlobalTransform;
    }

    /// <summary>A point in Quantum's 2D axes (units, y up) in the entity node's local space (pixels, y down).</summary>
    static Vector2 ToLocal(Vector2 quantum) {
      var pixels = GodotSpace.PixelsPerUnit.AsFloat;
      return new Vector2(quantum.X * pixels, -quantum.Y * pixels);
    }

    /// <summary>The inverse of <see cref="ToLocal"/>.</summary>
    static Vector2 FromLocal(Vector2 local) {
      var pixels = GodotSpace.PixelsPerUnit.AsFloat;
      return new Vector2(local.X / pixels, -local.Y / pixels);
    }
  }
}
#endif
