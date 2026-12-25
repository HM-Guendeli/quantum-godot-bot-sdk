#if TOOLS
namespace Quantum.Editor {
  using System.Collections.Generic;
  using System.Linq;
  using Godot;

  /// <summary>
  /// "Quantum → Build Ragdoll" in the Scene dock's context menu of a <see cref="Skeleton3D"/>: builds the ragdoll limbs
  /// of the edited scene, an entity prototype scene, with <see cref="QuantumRagdollBuilder"/> as one undo step. The new limb container
  /// replaces the scene root's old one, and a root without a <see cref="QuantumEntityPrototype"/> or a
  /// <see cref="QuantumEntityView"/> gets one, since nested member views bind through the root's view. Added and removed
  /// by <see cref="QuantumEditorPlugin"/>. Editor main thread.
  /// </summary>
  [Tool]
  public partial class QuantumRagdollMenu : EditorContextMenuPlugin {
    /// <summary>The submenu's name in the Scene dock's context menu.</summary>
    internal const string MenuName = "Quantum";

    /// <summary>The submenu's item.</summary>
    internal const string BuildItem = "Build Ragdoll";

    public override void _PopupMenu(string[] paths) {
      var root = EditorInterface.Singleton.GetEditedSceneRoot();
      if (paths.Length != 1 || root?.GetNodeOrNull(paths[0]) is not Skeleton3D skeleton) {
        return;
      }
      // Godot frees the submenu on every popup, with its signal connections, so a new one is made each time.
      AddContextSubmenuItem(MenuName, BuildMenu(skeleton));
    }

    /// <summary>The "Quantum" submenu for <paramref name="skeleton"/>, with the one item that builds its ragdoll.</summary>
    internal static PopupMenu BuildMenu(Skeleton3D skeleton) {
      var menu = new PopupMenu();
      menu.AddItem(BuildItem);
      // A menu Godot frees with its connections: a C# event is fine here (DEC-082 is about connections we remove).
      menu.IdPressed += _ => {
        var root = EditorInterface.Singleton.GetEditedSceneRoot();
        if (root != null && IsInstanceValid(skeleton)) {
          Build(root, skeleton, EditorInterface.Singleton.GetEditorUndoRedo());
        }
      };
      return menu;
    }

    /// <summary>
    /// Builds the ragdoll of <paramref name="skeleton"/> below <paramref name="root"/>, the edited scene's root, as the
    /// undo action "Build Ragdoll" of <paramref name="undo"/>, and returns the new limb container, owned by the root. A
    /// root that is no <see cref="Node3D"/> or a skeleton the builder refuses is an editor error and builds nothing (null).
    /// </summary>
    internal static Node3D Build(Node root, Skeleton3D skeleton, EditorUndoRedoManager undo) {
      if (root is not Node3D root3D) {
        GD.PushError($"Build Ragdoll: the scene root '{root.Name}' is no Node3D; a ragdoll scene's root is the entity's Node3D.");
        return null;
      }
      var errors = new List<string>();
      var limbs = QuantumRagdollBuilder.Build(root3D, skeleton, errors);
      foreach (var error in errors) {
        GD.PushError(error);
      }
      if (limbs == null) {
        return null;
      }
      var added = new List<Node> { limbs };
      if (PrototypeBaker.RootPrototype(root) == null) {
        added.Add(new QuantumEntityPrototype { Name = "Prototype" });
      }
      if (!QuantumSceneBaker.IsView(root) && !root.GetChildren().Any(QuantumSceneBaker.IsView)) {
        added.Add(new QuantumEntityView { Name = "View" });
      }
      var old = root.GetNodeOrNull(QuantumRagdollBuilder.LimbsName);

      // Undo operations run in the order they are added, as the do operations: the old container leaves before the new
      // one takes its name, and comes back after it left.
      undo.CreateAction("Build Ragdoll", UndoRedo.MergeMode.Disable, root);
      if (old != null) {
        undo.AddDoMethod(root, Node.MethodName.RemoveChild, old);
      }
      foreach (var node in added) {
        undo.AddDoMethod(root, Node.MethodName.AddChild, node, true);
        foreach (var owned in SelfAndDescendants(node)) {
          undo.AddDoMethod(owned, Node.MethodName.SetOwner, root);
        }
        undo.AddDoReference(node);
        undo.AddUndoMethod(root, Node.MethodName.RemoveChild, node);
      }
      if (old != null) {
        undo.AddUndoMethod(root, Node.MethodName.AddChild, old);
        undo.AddUndoMethod(root, Node.MethodName.MoveChild, old, old.GetIndex());
        // Leaving the tree clears the owners outside the removed branch: they are set again.
        foreach (var owned in SelfAndDescendants(old).Where(n => n.Owner == root)) {
          undo.AddUndoMethod(owned, Node.MethodName.SetOwner, root);
        }
        undo.AddUndoReference(old);
      }
      undo.CommitAction();
      return limbs;
    }

    static IEnumerable<Node> SelfAndDescendants(Node node) {
      yield return node;
      foreach (var child in node.GetChildren()) {
        foreach (var descendant in SelfAndDescendants(child)) {
          yield return descendant;
        }
      }
    }
  }
}
#endif
