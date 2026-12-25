namespace Quantum {
  /// <summary>
  /// <see cref="EventDispatcher"/> for Godot: a freed Godot object is never called and its subscriptions are removed
  /// (<see cref="GodotListenerStatus"/>). The global instance is <see cref="QuantumEvent.Dispatcher"/>. Main thread
  /// only.
  /// </summary>
  public class GodotEventDispatcher : EventDispatcher {
    /// <inheritdoc cref="GodotListenerStatus.Get"/>
    protected override ListenerStatus GetListenerStatus(object listener, uint flags) {
      return GodotListenerStatus.Get(listener, flags);
    }
  }
}
