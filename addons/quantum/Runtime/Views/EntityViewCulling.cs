namespace Quantum {
  /// <summary>
  /// Which entities get a view at all (<see cref="EntityViewManager.Culling"/>), a port of Unity's
  /// <c>IQuantumEntityViewCulling</c> on <c>QuantumEntityViewUpdater.Culling</c>. A left-out entity is never instantiated
  /// or bound; when an entity with a view is left out, its view goes after the events of that update, as when the entity
  /// is destroyed, and it comes back when the entity is in again.
  /// </summary>
  public enum EntityViewCulling {
    /// <summary>Every entity with a view.</summary>
    All,

    /// <summary>
    /// Only the entities the predicted frame simulates: an entity that prediction culling leaves out of the predicted
    /// frame (<c>Frame.IsCulled</c>) gets no <see cref="EntityViewBindBehaviour.NonVerified"/> view. Views bound to the
    /// verified frame are not culled.
    /// </summary>
    Predicted,

    /// <summary>
    /// The entities <see cref="EntityViewManager.CullingFilter"/> lets in, dynamic and map entities alike; every entity
    /// while no filter is set.
    /// </summary>
    Custom,
  }
}
