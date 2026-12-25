namespace Quantum {
  /// <summary>
  /// One toggleable static of a level, as the baker wrote it into the asset index's static links (DEC-148): the
  /// <see cref="QuantumStaticCollider"/> marker, as a node path relative to the level's <see cref="QuantumMap"/> node, and
  /// the collider indices of its body's statics, <see cref="FirstIndex"/> up to <see cref="FirstIndex"/> +
  /// <see cref="IndexCount"/> in <c>Map.StaticColliders3D</c> or <c>StaticColliders2D</c> (the marker's body tells
  /// which). A body's shapes bake one after another, so its statics are one range.
  /// </summary>
  internal readonly struct QuantumStaticLink {
    public QuantumStaticLink(string marker, int firstIndex, int indexCount) {
      Marker = marker;
      FirstIndex = firstIndex;
      IndexCount = indexCount;
    }

    /// <summary>The marker's node path, relative to the level's <see cref="QuantumMap"/> node.</summary>
    public string Marker { get; }

    /// <summary>The collider index of the body's first static.</summary>
    public int FirstIndex { get; }

    /// <summary>How many statics the body baked into; at least one.</summary>
    public int IndexCount { get; }
  }
}
