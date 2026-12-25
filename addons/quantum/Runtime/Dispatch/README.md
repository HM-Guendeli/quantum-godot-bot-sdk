# Callback and event dispatchers (`Runtime/Dispatch/`)

Quantum publishes callbacks (`CallbackGameStarted`, `CallbackPollInput`, ...) and events (declared in `.qtn` files)
through dispatchers, which call every subscribed handler. In Godot a listener can be a freed node, and calling it
throws `ObjectDisposedException` or acts on stale state. These dispatchers port the listener rules of Quantum's Unity
integration (`GetUnityListenerStatus`), so a freed node is never called and its subscriptions are removed. Design:
`docs/architecture/session-runtime.md` (SR), "Callback and event dispatchers".

| Class | Does |
|---|---|
| `GodotCallbackDispatcher : CallbackDispatcher` | Overrides `GetListenerStatus` with the rules below. The protected constructor takes a callback type map, for a derived dispatcher that adds its own callback types after the built-in ones. |
| `GodotEventDispatcher : EventDispatcher` | Overrides `GetListenerStatus` with the rules below. |
| `GodotListenerStatus` (internal) | The rules and the one custom subscription flag, `OnlyWhileProcessing`. |
| `QuantumStaticDispatcherAdapter<TDispatcher, TDispatchableBase>` | The global `Dispatcher` and the static helpers: `Subscribe`, `SubscribeManual`, `Unsubscribe`, `UnsubscribeListener`. |
| `QuantumCallback`, `QuantumEvent` | The two global instances (`QuantumCallback.Dispatcher`, `QuantumEvent.Dispatcher`) that `Init` passes to every runner. |

## Rules

`GetListenerStatus(listener, flags)`:

1. `null` is dead.
2. A `GodotObject` that is no longer valid (`GodotObject.IsInstanceValid`) is dead: the dispatcher never calls it and
   removes its subscriptions. This holds for every Godot object, however it subscribed (`Subscribe`,
   `SubscribeManual(listener, ...)` or the dispatcher's own `Subscribe`).
3. A `Node` subscribed with `OnlyWhileProcessing` is inactive (skipped, still subscribed) while it is outside the tree
   or cannot process (`Node.CanProcess`: `ProcessMode.Disabled`, or pausable in a paused tree).
4. Everything else is active.

## Usage

```csharp
public partial class Hud : Node {
  public override void _Ready() {
    QuantumCallback.Subscribe(this, (CallbackGameStarted c) => GD.Print("started"));
    QuantumEvent.Subscribe(this, (EventPlayerHit e) => GD.Print($"hit at tick {e.Tick}"), filter: game => game == myGame);
  }
}
```

`Subscribe(listener, handler, filter = null, once = false, onlyWhileProcessing = true)` ties the subscription to the
Godot object: freeing the node ends it. `onlyWhileProcessing` defaults to `true`, as Unity's `onlyIfActiveAndEnabled`
does: a pooled node removed from the tree, a disabled node and a pausable node in a paused tree receive nothing. Pass
`false` for a node that must receive callbacks while the tree is paused (the runner keeps pumping when paused), or
give the node `ProcessMode.Always`. `SubscribeManual(handler)` lasts until the result is disposed. The rest of the
dispatcher API (`IsListenerSubscribed`, `RemoveDeadListeners`, `Clear`) is on `QuantumCallback.Dispatcher` and
`QuantumEvent.Dispatcher`.

Left out of Unity's helpers: the game-mode, runner and runner-id overloads (a `filter` does the same), the
`onlyIfEntityViewBound` option (a view subscribes with `QuantumEntityView.SubscribeEvent` or `SubscribeCallback`,
which last while it is bound, `Runtime/Views/README.md`) and the default callback handlers.

## Invariants

- A freed Godot object's handler is never called, also when an earlier handler of the same publish frees it.
- Quantum removes a dead subscription when its type is published and in `RemoveDeadListeners()`. Unity also sweeps
  every frame with a hidden worker object; here the `QuantumRuntime` autoload calls `RemoveDeadListeners()` on both
  global dispatchers once per frame (`Runtime/README.md`), so a dead subscription of a type that is rarely published
  does not stay in the list. A dispatcher of your own is not swept.
- A listener that is a `RefCounted` (for example a `Resource`) is kept alive by its subscription, because the
  dispatcher holds the managed wrapper; unsubscribe it explicitly.
- The rules make no Godot call for a listener that is not a Godot object; for a Godot object `IsInstanceValid` is a
  managed check, and only `OnlyWhileProcessing` nodes cost one engine call (`CanProcess`, which is `false` outside the
  tree) per publish.

## Threading

Main thread only (DEC-020): Quantum publishes callbacks and events synchronously inside `Service()`, which the runner
node calls from `_Process`. Subscribe and unsubscribe on the main thread too; the dispatchers are not thread-safe.

## How to test

`project/tests/Dispatch/DispatcherSuite.cs`, a headless Godot suite: every case runs for callbacks and events. Events
go through the global `QuantumEvent` with the release's public `EventGameResult`; callbacks go through `TestCallbacks`,
the same static helpers over a `GodotCallbackDispatcher` with a test callback type, because every built-in callback has
an internal constructor. From the repository root:

```bash
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip>   # every step
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite DispatcherSuite
```
