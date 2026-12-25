#if TOOLS
namespace Quantum.Editor {
  using System;
  using Godot;

  /// <summary>
  /// One item of "Create New → Quantum Scene" (<see cref="QuantumSceneCreateMenu"/>): where it is in the menu, the file
  /// it writes and the node tree it writes there. The table is <see cref="QuantumSceneTemplates.All"/>.
  /// </summary>
  internal sealed class QuantumSceneTemplate {
    public QuantumSceneTemplate(string submenu, string label, string name, string description, Func<string, Node> build) {
      Submenu = submenu;
      Label = label;
      Name = name;
      Description = description;
      Build = build;
    }

    /// <summary>The submenu that holds the item, Unity's: <c>2D</c>, <c>3D</c>, or null for the menu itself.</summary>
    public string Submenu { get; }

    /// <summary>The menu item's text, Unity's item name.</summary>
    public string Label { get; }

    /// <summary>The root node's and the file's name, numbered when the file exists.</summary>
    public string Name { get; }

    /// <summary>What the scene holds, the item's tooltip.</summary>
    public string Description { get; }

    /// <summary>
    /// Builds the scene's node tree, its root named by the argument and owning every node below it, out of the tree and
    /// without GUIDs.
    /// </summary>
    public Func<string, Node> Build { get; }
  }
}
#endif
