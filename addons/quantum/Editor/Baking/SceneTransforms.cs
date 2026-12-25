#if TOOLS
namespace Quantum.Editor {
  using Godot;

  /// <summary>
  /// Global transforms of the nodes of a scene the baker reads outside the tree, composed from the local ones as Godot
  /// composes them, so none of the scene's scripts has to run. Used by <see cref="StaticsBaker"/> and
  /// <see cref="PrototypeBaker"/>. Editor main thread.
  /// </summary>
  internal static class SceneTransforms {
    /// <summary>
    /// The global transform Godot gives <paramref name="node"/> in the tree: a <c>Node3D</c> is relative to its parent
    /// when that is a <c>Node3D</c> and it is not <c>TopLevel</c>.
    /// </summary>
    public static Godot.Transform3D GlobalTransform(Node3D node) {
      var transform = node.Transform;
      for (var current = node; !current.TopLevel && current.GetParent() is Node3D parent; current = parent) {
        transform = parent.Transform * transform;
      }
      return transform;
    }

    /// <summary>
    /// The global transform Godot gives <paramref name="item"/> in the tree: a <c>CanvasItem</c> is relative to its
    /// parent when that is a <c>CanvasItem</c> and it is not <c>TopLevel</c>.
    /// </summary>
    public static Godot.Transform2D GlobalTransform(CanvasItem item) {
      var transform = item.GetTransform();
      for (var current = item; !current.TopLevel && current.GetParent() is CanvasItem parent; current = parent) {
        transform = parent.GetTransform() * transform;
      }
      return transform;
    }
  }
}
#endif
