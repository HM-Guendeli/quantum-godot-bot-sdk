namespace Quantum {
  using Godot;

  /// <summary>
  /// One view of the view registry (DEC-036), as the baker wrote it into the asset index: the scene the view manager
  /// instantiates for an <see cref="EntityView"/> asset GUID. Given out by <see cref="QuantumAssetDB.TryGetView"/>,
  /// which builds new node paths for every call, so the caller owns them.
  /// </summary>
  public readonly struct QuantumViewEntry {
    internal QuantumViewEntry(string scenePath, NodePath root, NodePath[] nested, EntityViewBindBehaviour bindBehaviour) {
      ScenePath = scenePath;
      Root = root;
      Nested = nested;
      BindBehaviour = bindBehaviour;
    }

    /// <summary>The <c>res://</c> path of the view scene.</summary>
    public string ScenePath { get; }

    /// <summary>The root <c>QuantumEntityView</c>, relative to the scene root.</summary>
    public NodePath Root { get; }

    /// <summary>The nested members' <c>QuantumEntityView</c>s, relative to the scene root, index-aligned with <c>EntityPrototype.Nested</c>.</summary>
    public NodePath[] Nested { get; }

    /// <summary>The root view's bind behaviour, so the manager picks the frame before it instantiates anything.</summary>
    public EntityViewBindBehaviour BindBehaviour { get; }
  }
}
