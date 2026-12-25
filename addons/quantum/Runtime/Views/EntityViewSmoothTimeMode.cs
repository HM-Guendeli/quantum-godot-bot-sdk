namespace Quantum {
  /// <summary>
  /// Where a view's exponential decay smoothing time comes from (<see cref="QuantumEntityView.SmoothTimeMode"/>), a port
  /// of Unity's <c>QuantumEntityView.OverrideSmoothTime</c>: off is <see cref="Auto"/>, on is <see cref="Custom"/>.
  /// </summary>
  public enum EntityViewSmoothTimeMode {
    /// <summary>
    /// The simulation delta time (<c>1 / UpdateFPS</c>) for a predicted entity and
    /// <see cref="EntityViewManager.CulledSmoothTimeFactor"/> times that for a culled one.
    /// </summary>
    Auto,

    /// <summary><see cref="QuantumEntityView.SmoothTime"/>, for predicted and culled entities alike.</summary>
    Custom,
  }
}
