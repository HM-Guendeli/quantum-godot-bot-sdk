namespace Quantum {
  using System;

  /// <summary>
  /// Starts the recording that a runner's <see cref="SessionRunner.RecordingFlags"/> ask for when its game starts, ported
  /// from Unity's <c>QuantumCallbackHandler_StartRecording</c>: input (on a resync from the next verified frame) and
  /// checksums. Unity finds the runner in its runner registry; here the game's session knows it
  /// (<c>DeterministicSession.Runner</c>), so one subscription serves every runner of a dispatcher. Godot-free: Godot's
  /// <c>QuantumRuntime</c> subscribes it on the global callback dispatcher, the .NET tests on their own.
  /// Not thread-safe: Quantum publishes <see cref="CallbackGameStarted"/> on the thread that calls
  /// <c>SessionRunner.Service()</c>.
  /// </summary>
  /// <example><code>
  /// using var recording = StartRecordingHandler.Subscribe(arguments.CallbackDispatcher);
  /// var runner = SessionRunner.Start(arguments);   // arguments.RecordingFlags = RecordingFlags.Input | RecordingFlags.Checksums
  /// </code></example>
  public static class StartRecordingHandler {
    /// <summary>Subscribes the handler to <see cref="CallbackGameStarted"/> on <paramref name="callbacks"/>.</summary>
    /// <param name="callbacks">The callback dispatcher of the sessions to record (<c>Arguments.CallbackDispatcher</c>).</param>
    /// <returns>The subscription; dispose it to unsubscribe.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="callbacks"/> is null.</exception>
    public static IDisposable Subscribe(DispatcherBase callbacks) {
      if (callbacks == null) {
        throw new ArgumentNullException(nameof(callbacks));
      }
      return callbacks.SubscribeManual<CallbackGameStarted>(OnGameStarted);
    }

    static void OnGameStarted(CallbackGameStarted callback) {
      if (callback.Game.Session?.Runner is not SessionRunner runner) {
        return;
      }

      var game = callback.Game;
      var flags = runner.RecordingFlags;
      if (callback.IsResync) {
        if ((flags & RecordingFlags.Input) != 0) {
          // A resynced game holds no input before its snapshot: record from the next frame on.
          game.StartRecordingInput(game.Frames.Verified.Number + 1);
        }
      } else {
        if ((flags & RecordingFlags.Input) != 0) {
          game.StartRecordingInput();
        }
        if ((flags & RecordingFlags.Checksums) != 0) {
          game.StartRecordingChecksums();
        }
      }
    }
  }
}
