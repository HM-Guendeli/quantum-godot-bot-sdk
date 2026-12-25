namespace Quantum {
  /// <summary>
  /// Which frame a view binds to, ported from Unity's <c>QuantumEntityViewBindBehaviour</c>: the view of an entity is
  /// created when the entity appears in the predicted frame, or only once it is in the verified frame. A verified view
  /// shows local entities with a delay; a non-verified one may be destroyed again when the server's input contradicts
  /// the prediction. The baker stores the root view's value in the asset index (<see cref="QuantumViewEntry"/>).
  /// </summary>
  public enum EntityViewBindBehaviour {
    /// <summary>The view is created for an entity of the predicted frame.</summary>
    NonVerified,

    /// <summary>The view is created for an entity of the verified frame.</summary>
    Verified,
  }
}
