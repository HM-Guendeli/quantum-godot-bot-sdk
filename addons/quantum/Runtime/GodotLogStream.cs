namespace Quantum {
  using System;
  using Godot;

  /// <summary>
  /// A Quantum <see cref="LogStream"/> that writes to Godot's log: info lines with <see cref="GD.Print(string)"/>,
  /// warnings with <see cref="GD.PushWarning(string)"/>, errors and exceptions with <see cref="GD.PushError(string)"/>.
  /// <see cref="QuantumRuntime"/> passes <see cref="Create"/> to <c>Log.Initialize</c>, as Unity's logger does.
  /// Called from any thread: threaded systems and the task runner log from worker threads, and Godot's print and error
  /// functions are thread-safe.
  /// </summary>
  internal sealed class GodotLogStream : LogStream {
    readonly LogLevel _level;
    readonly string _prefix;

    GodotLogStream(LogLevel level, string prefix) {
      _level = level;
      _prefix = prefix;
    }

    /// <summary>The <see cref="Quantum.Log.CreateLogStreamDelegate"/>: one stream per level, debug and trace lines prefixed.</summary>
    public static LogStream Create(LogLevel level, LogFlags flags, TraceChannels channel) {
      var prefix = (flags & LogFlags.Trace) != 0 ? $"[TRACE {channel}] " : (flags & LogFlags.Debug) != 0 ? "[DEBUG] " : "";
      return new GodotLogStream(level, prefix);
    }

    public override void Log(string message) {
      Write(_prefix + message);
    }

    public override void Log(Exception error) {
      Write(_prefix + error);
    }

    public override void Log(string message, Exception error) {
      Write($"{_prefix}{message}{System.Environment.NewLine}{error}");
    }

    public override void Log(ILogSource source, string message, Exception error) {
      Log(message, error);
    }

    void Write(string text) {
      switch (_level) {
        case LogLevel.Error:
          GD.PushError(text);
          break;
        case LogLevel.Warn:
          GD.PushWarning(text);
          break;
        default:
          GD.Print(text);
          break;
      }
    }
  }
}
