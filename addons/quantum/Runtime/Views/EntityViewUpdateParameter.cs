namespace Quantum {
  /// <summary>
  /// What the <see cref="EntityViewManager"/> computes once per view update for every view's transform update, a port of
  /// Unity's <c>QuantumEntityView.UpdateViewParameter</c>.
  /// </summary>
  internal struct EntityViewUpdateParameter {
    /// <summary>The time since the previous view update on the simulation's clock (DEC-093), in seconds.</summary>
    public double DeltaTime;

    /// <summary>The error decay factor of the Auto smoothing time for a predicted entity, <c>1 − exp(−Δt / 1 tick)</c>.</summary>
    public float Alpha;

    /// <summary>The error decay factor of the Auto smoothing time for a culled entity.</summary>
    public float CulledAlpha;

    /// <summary>
    /// How far the session is between the previous predicted tick and the newest one, 0 to 1
    /// (<c>QuantumGame.InterpolationFactor</c>).
    /// </summary>
    public float InterpolationFactor;

    /// <summary>
    /// Whether the session predicts and rolls back, so a shown tick can be corrected (<c>Session.IsPredicted</c>, false
    /// in lockstep).
    /// </summary>
    public bool CorrectErrors;

    /// <summary>
    /// Show the predicted tick as it is: no interpolation, and the misprediction error is dropped. Set on activation and
    /// after <see cref="EntityViewManager.TeleportAll"/>.
    /// </summary>
    public bool Teleport;
  }
}
