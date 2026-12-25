namespace Quantum {
  using System;
  using System.Text;
  using Godot;

  /// <summary>
  /// The game side of the editor's "Quantum Frame Diff" panel, Unity's <c>QuantumCallbackHandler_FrameDiffer</c> for a
  /// game that runs in another process than the editor. After a checksum error every client sends its verified frame of
  /// that tick and the server relays each one to every client, so each game raises one
  /// <see cref="CallbackChecksumErrorFrameDump"/> per client, its own included. While registered, each of them becomes
  /// one <see cref="QuantumStateProtocol.DumpMessage"/>: runner id, frame number, actor id, the actor's Photon nickname
  /// and the dump text (<see cref="CallbackChecksumErrorFrameDump.FrameDump"/>, read inside the callback, which is the
  /// only time it can be read), compressed with Quantum's <see cref="Compression"/>. <see cref="QuantumRuntime"/>
  /// registers it only when <see cref="EngineDebugger.IsActive"/>. Main thread: Quantum raises the callback inside
  /// <c>Service()</c>.
  /// </summary>
  internal sealed class QuantumFrameDumpSender {
    readonly Action<string, Godot.Collections.Array> _send;
    readonly int _maxDumpBytes;
    IDisposable _subscription;

    public QuantumFrameDumpSender() : this(EngineDebugger.SendMessage, QuantumStateProtocol.MaxDumpBytes) {
    }

    /// <param name="send">Sends a message to the editor; the tests capture it.</param>
    /// <param name="maxDumpBytes">The largest compressed dump that is sent.</param>
    internal QuantumFrameDumpSender(Action<string, Godot.Collections.Array> send, int maxDumpBytes) {
      _send = send;
      _maxDumpBytes = maxDumpBytes;
    }

    /// <summary>Subscribes to <see cref="CallbackChecksumErrorFrameDump"/>; does nothing when registered.</summary>
    public void Register() {
      _subscription ??= QuantumCallback.SubscribeManual<CallbackChecksumErrorFrameDump>(Send);
    }

    /// <summary>Unsubscribes; does nothing when not registered.</summary>
    public void Unregister() {
      _subscription?.Dispose();
      _subscription = null;
    }

    /// <summary>
    /// Sends the dump of <paramref name="callback"/>, or logs an error when its compressed text is larger than the
    /// debugger channel carries.
    /// </summary>
    void Send(CallbackChecksumErrorFrameDump callback) {
      var runner = QuantumRunner.FindRunner(callback.Game);
      var dump = Compression.CompressString(callback.FrameDump ?? "", Encoding.UTF8);
      if (dump.Length > _maxDumpBytes) {
        GD.PushError($"The frame dump of actor {callback.ActorId} for frame {callback.FrameNumber} is more than the {_maxDumpBytes} compressed bytes the debugger channel carries; it is not sent to the Quantum Frame Diff panel.");
        return;
      }
      using var data = new Godot.Collections.Array {
        runner?.Id ?? "",
        callback.FrameNumber,
        callback.ActorId,
        Nickname(runner, callback.ActorId),
        dump,
      };
      _send(QuantumStateProtocol.DumpMessage, data);
    }

    /// <summary>The Photon nickname of <paramref name="actorId"/> in the runner's room, or empty (Unity's <c>TryGetPhotonNickname</c>).</summary>
    static string Nickname(QuantumRunner runner, int actorId) {
      var players = runner?.NetworkClient?.CurrentRoom?.Players;
      return players != null && players.TryGetValue(actorId, out var player) && player != null ? player.NickName ?? "" : "";
    }
  }
}
