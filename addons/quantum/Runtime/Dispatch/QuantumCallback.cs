namespace Quantum {
  using System;

  /// <summary>
  /// Quantum callbacks (raised by the session, for example <see cref="CallbackGameStarted"/> or
  /// <see cref="CallbackPollInput"/>): the global <see cref="GodotCallbackDispatcher"/> and its static helpers.
  /// Main thread only.
  /// </summary>
  /// <example><code>
  /// // Removed automatically when the node is freed; skipped while the node cannot process.
  /// QuantumCallback.Subscribe(this, (CallbackGameStarted c) => GD.Print($"started {c.Game.Session.GameMode}"));
  /// // Lasts until disposed.
  /// var subscription = QuantumCallback.SubscribeManual((CallbackPluginDisconnect c) => GD.PushError(c.Reason));
  /// subscription.Dispose();
  /// </code></example>
  public abstract class QuantumCallback : QuantumStaticDispatcherAdapter<GodotCallbackDispatcher, CallbackBase> {
    QuantumCallback() {
      throw new NotSupportedException();
    }
  }
}
