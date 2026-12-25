namespace Quantum {
  using System;
  using Godot;

  /// <summary>
  /// The global dispatcher of <see cref="QuantumCallback"/> and <see cref="QuantumEvent"/> and their static helpers,
  /// ported from Unity's <c>QuantumUnityStaticDispatcherAdapter</c>. <c>Init</c> passes <see cref="Dispatcher"/> to every
  /// runner, so several runners in one process share it; callbacks and events carry their game, so a listener can
  /// filter. Main thread only.
  /// </summary>
  /// <typeparam name="TDispatcher">The dispatcher type.</typeparam>
  /// <typeparam name="TDispatchableBase">The base type of what the dispatcher publishes.</typeparam>
  public abstract class QuantumStaticDispatcherAdapter<TDispatcher, TDispatchableBase>
    where TDispatcher : DispatcherBase, new()
    where TDispatchableBase : IDispatchable {

    // ReSharper disable once StaticMemberInGenericType
    static readonly TDispatcher _dispatcher = new TDispatcher();

    /// <summary>The global dispatcher instance.</summary>
    public static TDispatcher Dispatcher => _dispatcher;

    /// <summary>
    /// Creates a subscription whose lifetime is tied to <paramref name="listener"/>: once the Godot object is freed,
    /// the handler is never called again and the subscription is removed.
    /// </summary>
    /// <param name="listener">The Godot object that listens, usually the subscribing node.</param>
    /// <param name="handler">The handler.</param>
    /// <param name="filter">Optional filter; when it returns <see langword="false"/> for the game, the handler is not called.</param>
    /// <param name="once">Call <paramref name="handler"/> once, then remove the subscription.</param>
    /// <param name="onlyWhileProcessing">
    /// Call the handler only while the listener node is inside the tree and can process (<see cref="Node.CanProcess"/>):
    /// a node outside the tree, disabled or paused is skipped but stays subscribed. Ignored for a listener that is not
    /// a node.
    /// </param>
    /// <returns>A subscription for <see cref="Unsubscribe"/>.</returns>
    public static DispatcherSubscription Subscribe<TDispatchable>(GodotObject listener, DispatchableHandler<TDispatchable> handler,
      DispatchableFilter filter = null, bool once = false, bool onlyWhileProcessing = true)
      where TDispatchable : TDispatchableBase {
      return Dispatcher.Subscribe(listener, handler, once, GodotListenerStatus.Flags(onlyWhileProcessing), filter);
    }

    /// <summary>Creates a subscription that lasts until the result is disposed.</summary>
    /// <param name="handler">The handler.</param>
    /// <param name="filter">Optional filter; when it returns <see langword="false"/> for the game, the handler is not called.</param>
    /// <param name="once">Call <paramref name="handler"/> once, then remove the subscription.</param>
    public static IDisposable SubscribeManual<TDispatchable>(DispatchableHandler<TDispatchable> handler, DispatchableFilter filter = null, bool once = false)
      where TDispatchable : TDispatchableBase {
      return Dispatcher.SubscribeManual(handler, once, filter);
    }

    /// <summary>Cancels one subscription.</summary>
    /// <returns><see langword="true"/> if the subscription existed.</returns>
    public static bool Unsubscribe(DispatcherSubscription subscription) {
      return Dispatcher.Unsubscribe(subscription);
    }

    /// <summary>Cancels every subscription of <paramref name="listener"/>.</summary>
    /// <returns><see langword="true"/> if the listener had a subscription.</returns>
    public static bool UnsubscribeListener(object listener) {
      return Dispatcher.UnsubscribeListener(listener);
    }

    /// <summary>Cancels every subscription of <paramref name="listener"/> to <typeparamref name="TDispatchable"/>.</summary>
    /// <returns><see langword="true"/> if the listener had such a subscription.</returns>
    public static bool UnsubscribeListener<TDispatchable>(object listener) where TDispatchable : TDispatchableBase {
      return Dispatcher.UnsubscribeListener<TDispatchable>(listener);
    }
  }
}
