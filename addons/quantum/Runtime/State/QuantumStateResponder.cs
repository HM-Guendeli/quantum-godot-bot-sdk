namespace Quantum {
  using System;
  using System.Collections.Generic;
  using Godot;
  using Quantum.Core;

  /// <summary>
  /// The game side of the editor's "Quantum State" panel. <see cref="QuantumRuntime"/> creates it when
  /// <see cref="EngineDebugger.IsActive"/> (a debug build run by the editor or with remote debugging) and
  /// <see cref="Register"/>s it while the runtime is in the tree: it registers the <see cref="QuantumStateProtocol.Capture"/>
  /// message capture and tells the editor it is there (<see cref="QuantumStateProtocol.ReadyMessage"/>). Each pull is
  /// answered once, with one <see cref="QuantumStateProtocol.FrameMessage"/> built by <see cref="QuantumStateReplyBuilder"/>;
  /// nothing is sent otherwise. A <see cref="QuantumStateProtocol.Command"/> becomes one of Quantum's own
  /// <see cref="DebugCommand"/>s, sent to the runner's game with <see cref="DebugCommand.Send"/>, when it applies to the
  /// predicted frame and the build has them (<see cref="DebugCommand.IsEnabled"/>: <c>DEBUG</c> defined). Captures run on the main thread in Godot's debugger poll, outside <c>Service()</c>.
  /// </summary>
  internal sealed class QuantumStateResponder {
    readonly Node _runtime;
    readonly Action<string, Godot.Collections.Array> _send;
    readonly QuantumStateRequest _request = new();
    readonly QuantumStateReplyBuilder _builder = new();
    readonly QuantumStateCommand _command = new();
    readonly List<QuantumRunner> _runners = new();
    bool _registered;

    /// <param name="runtime">The node whose runner nodes are inspected: <see cref="QuantumRuntime"/>.</param>
    public QuantumStateResponder(Node runtime) : this(runtime, EngineDebugger.SendMessage) {
    }

    /// <param name="runtime">The node whose runner nodes are inspected.</param>
    /// <param name="send">Sends a message to the editor; the tests capture it.</param>
    internal QuantumStateResponder(Node runtime, Action<string, Godot.Collections.Array> send) {
      _runtime = runtime;
      _send = send;
    }

    /// <summary>Registers the capture and sends <see cref="QuantumStateProtocol.ReadyMessage"/>; does nothing when registered.</summary>
    public void Register() {
      if (_registered) {
        return;
      }
      _registered = true;
      EngineDebugger.RegisterMessageCapture(QuantumStateProtocol.Capture, Callable.From<string, Godot.Collections.Array, bool>(OnMessage));
      using var empty = new Godot.Collections.Array();
      _send(QuantumStateProtocol.ReadyMessage, empty);
    }

    /// <summary>Removes the capture; does nothing when not registered.</summary>
    public void Unregister() {
      if (!_registered) {
        return;
      }
      _registered = false;
      EngineDebugger.UnregisterMessageCapture(QuantumStateProtocol.Capture);
    }

    /// <summary>
    /// The capture (the prefix is stripped): answers <see cref="QuantumStateProtocol.Pull"/> with one frame message and
    /// sends a <see cref="QuantumStateProtocol.Command"/> as a <see cref="DebugCommand"/>. False for any other message,
    /// for a pull whose data is malformed, which gets no answer, and for a command that is malformed or was not sent.
    /// </summary>
    internal bool OnMessage(string message, Godot.Collections.Array data) {
      switch (message) {
        case QuantumStateProtocol.Pull:
          if (!_request.Read(data)) {
            return false;
          }
          using (var reply = _builder.Build(_runtime, _request)) {
            _send(QuantumStateProtocol.FrameMessage, reply);
          }
          return true;
        case QuantumStateProtocol.Command:
          return _command.Read(data) && Execute(_command);
        default:
          return false;
      }
    }

    /// <summary>
    /// Whether <paramref name="game"/> takes debug commands: the build has them (<see cref="DebugCommand.IsEnabled"/>:
    /// <c>DEBUG</c> defined) and the session has a local player (a spectating session drops every command).
    /// </summary>
    internal static bool CanSendCommands(QuantumGame game) =>
      DebugCommand.IsEnabled && game?.Session is { IsSpectating: false };

    /// <summary>Sends <paramref name="command"/> to its runner's game; false when it takes no debug commands (<see cref="CanSendCommands"/>) or the command does not apply.</summary>
    bool Execute(QuantumStateCommand command) {
      QuantumStateReplyBuilder.FindRunning(_runtime, _runners);
      var runner = command.Runner < _runners.Count ? _runners[command.Runner] : null;
      _runners.Clear();
      return runner != null && CanSendCommands(runner.Game) && runner.Game.Frames.Predicted is { } frame && command.TryCreatePayload(frame, out var payload) && DebugCommand.Send(runner.Game, payload);
    }
  }
}
