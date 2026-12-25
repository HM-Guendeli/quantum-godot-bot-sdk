namespace Quantum {
  using Godot;

  /// <summary>
  /// Makes and takes back the spawned views of an <see cref="EntityViewManager"/> whose
  /// <see cref="EntityViewManager.Provider"/> is this node, for a game with its own pooling (Unity's
  /// <c>IQuantumEntityViewPool</c>). The manager then neither pools nor frees: it adds the instance as its child,
  /// binds and activates the view, and on despawn deactivates it, removes the instance from its children and hands the
  /// view back. Map entity and nested member views are bound, not spawned, and never come here. An interface, because a
  /// Godot signal cannot return the instance (DEC-034). Main thread, inside <c>Service()</c>.
  /// </summary>
  public interface IEntityViewProvider {
    /// <summary>
    /// A view of <paramref name="scene"/>, the view scene of the GUID <paramref name="view"/>: its root view
    /// (<see cref="QuantumEntityView.ViewGuid"/>), inside an instance whose root has no parent. A reused instance is
    /// fine; <see cref="QuantumEntityView.OnActivate"/> follows. <see langword="null"/> gives the entity no view in this
    /// view update; the manager asks again in the next.
    /// </summary>
    QuantumEntityView Acquire(AssetGuid view, PackedScene scene);

    /// <summary>
    /// Takes back <paramref name="view"/>, deactivated, whose instance root has just left the manager: keep it for a
    /// later <see cref="Acquire"/> of its <see cref="QuantumEntityView.ViewGuid"/>, or free it.
    /// </summary>
    void Release(QuantumEntityView view);
  }
}
