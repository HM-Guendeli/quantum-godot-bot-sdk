namespace Quantum {
  using System;

  /// <summary>
  /// The values <see cref="QuantumComponentList"/> stores, as one root object of <see cref="AssetPropertyCodec"/>: its one
  /// field makes the property paths <c>Components/count</c>, <c>Components/&lt;i&gt;/__type</c> and
  /// <c>Components/&lt;i&gt;/...</c>. One thread at a time, like the resource.
  /// </summary>
  [Serializable]
  internal sealed class QuantumComponentListValues {
    /// <summary>The component prototypes; an element is null until its type is picked.</summary>
    [SerializeReference]
    public ComponentPrototype[] Components = Array.Empty<ComponentPrototype>();
  }
}
