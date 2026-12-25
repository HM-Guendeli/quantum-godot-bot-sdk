namespace Quantum {
  /// <summary>
  /// A node of a view scene that gets the lifecycle calls of its <see cref="QuantumEntityView"/>, Unity's view
  /// components without their context. The view finds its listeners once, in its <c>_Ready</c>, among the nodes of its
  /// scene, and calls them after its own method (before it on deactivation). Each call runs in its own
  /// <c>try</c>/<c>catch</c>: an exception is logged and the other listeners and views go on. Main thread, inside
  /// <c>Service()</c>.
  /// </summary>
  public interface IEntityViewListener {
    /// <summary>The view was bound to its entity; <paramref name="frame"/> is the frame the entity was found in.</summary>
    void OnActivate(QuantumEntityView view, Frame frame);

    /// <summary>Called on every view update while the view is bound.</summary>
    void OnUpdateView(QuantumEntityView view);

    /// <summary>The view is about to be freed, pooled or, with <see cref="QuantumEntityView.ManualDisposal"/>, forgotten.</summary>
    void OnDeactivate(QuantumEntityView view);

    /// <summary>The manager switched to another game (<see cref="EntityViewManager.SetGame"/>); the view stays bound.</summary>
    void OnGameChanged(QuantumEntityView view);
  }
}
