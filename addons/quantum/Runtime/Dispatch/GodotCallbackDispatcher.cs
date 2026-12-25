namespace Quantum {
  using System;
  using System.Collections.Generic;

  /// <summary>
  /// <see cref="CallbackDispatcher"/> for Godot: a freed Godot object is never called and its subscriptions are
  /// removed (<see cref="GodotListenerStatus"/>). The global instance is <see cref="QuantumCallback.Dispatcher"/>.
  /// Main thread only.
  /// </summary>
  public class GodotCallbackDispatcher : CallbackDispatcher {
    /// <summary>Creates the dispatcher with Quantum's built-in callback types.</summary>
    public GodotCallbackDispatcher() { }

    /// <summary>
    /// Creates the dispatcher with a callback type mapping, for a derived dispatcher that adds its own callback types
    /// after <see cref="CallbackDispatcher.GetBuiltInTypes"/> (custom ids start at the built-in count).
    /// </summary>
    protected GodotCallbackDispatcher(Dictionary<Type, Int32> callbackTypes) : base(callbackTypes) { }

    /// <inheritdoc cref="GodotListenerStatus.Get"/>
    protected override ListenerStatus GetListenerStatus(object listener, uint flags) {
      return GodotListenerStatus.Get(listener, flags);
    }
  }
}
