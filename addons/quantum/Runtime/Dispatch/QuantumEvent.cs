namespace Quantum {
  using System;

  /// <summary>
  /// Quantum events (declared in <c>.qtn</c> files, raised by the simulation): the global
  /// <see cref="GodotEventDispatcher"/> and its static helpers. Main thread only.
  /// </summary>
  /// <example><code>
  /// // Removed automatically when the node is freed; skipped while the node cannot process.
  /// QuantumEvent.Subscribe(this, (EventPlayerHit e) => GD.Print($"player hit at tick {e.Tick}"));
  /// </code></example>
  public abstract class QuantumEvent : QuantumStaticDispatcherAdapter<GodotEventDispatcher, EventBase> {
    QuantumEvent() {
      throw new NotSupportedException();
    }
  }
}
