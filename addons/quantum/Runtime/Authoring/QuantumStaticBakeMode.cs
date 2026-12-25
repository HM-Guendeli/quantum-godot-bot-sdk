namespace Quantum {
  /// <summary>
  /// Which bodies of a level bake into static colliders (<see cref="QuantumMap.StaticBakeMode"/>, DEC-148): every
  /// <c>StaticBody2D/3D</c> and <c>Area2D/3D</c>, or only those with a <see cref="QuantumStaticCollider"/> marker, as in
  /// Unity. In both modes a marker's settings go into its body's statics.
  /// </summary>
  public enum QuantumStaticBakeMode {
    /// <summary>Every static body and area bakes (DEC-054); the default.</summary>
    All,

    /// <summary>Only the bodies with a <see cref="QuantumStaticCollider"/> child bake, as Unity bakes only its static collider components.</summary>
    MarkedOnly,
  }
}
