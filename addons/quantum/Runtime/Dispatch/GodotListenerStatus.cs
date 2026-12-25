namespace Quantum {
  using Godot;

  /// <summary>
  /// The listener rules of <see cref="GodotCallbackDispatcher"/> and <see cref="GodotEventDispatcher"/>, ported from
  /// Unity's <c>GetUnityListenerStatus</c>: a freed Godot object is dead, so its subscriptions are removed and it is
  /// never called. Main thread only.
  /// </summary>
  internal static class GodotListenerStatus {
    /// <summary>
    /// Subscription flag: the listener, when it is a <see cref="Node"/>, is called only while it is inside the tree and
    /// can process (<see cref="Node.CanProcess"/>); otherwise it is skipped but stays subscribed.
    /// </summary>
    internal const uint OnlyWhileProcessing = 1u << DispatcherHandlerFlags.CustomFlagsShift;

    /// <summary>Returns the subscription flags for the static <c>Subscribe</c> helpers.</summary>
    internal static uint Flags(bool onlyWhileProcessing) {
      return onlyWhileProcessing ? OnlyWhileProcessing : DispatcherHandlerFlags.None;
    }

    /// <summary>
    /// <c>null</c> and a Godot object that is no longer valid are dead; a node subscribed with
    /// <see cref="OnlyWhileProcessing"/> is inactive while it is outside the tree or cannot process; everything else
    /// is active.
    /// </summary>
    internal static DispatcherBase.ListenerStatus Get(object listener, uint flags) {
      if (listener == null) {
        return DispatcherBase.ListenerStatus.Dead;
      }

      if (listener is not GodotObject godotObject) {
        return DispatcherBase.ListenerStatus.Active;
      }

      if (!GodotObject.IsInstanceValid(godotObject)) {
        return DispatcherBase.ListenerStatus.Dead;
      }

      // CanProcess is false for a node outside the tree, so it covers both conditions with one engine call.
      if ((flags & OnlyWhileProcessing) != 0 && godotObject is Node node && !node.CanProcess()) {
        return DispatcherBase.ListenerStatus.Inactive;
      }

      return DispatcherBase.ListenerStatus.Active;
    }
  }
}
