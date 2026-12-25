namespace Quantum {
  using System;

  /// <summary>
  /// The Quantum <see cref="LogStream"/> of the NUnit tests: hands each line, with its level, to
  /// <see cref="QuantumTestLog"/>. Called from any thread.
  /// </summary>
  public sealed class QuantumTestLogStream : LogStream {
    readonly LogLevel _level;
    readonly string _prefix;

    QuantumTestLogStream(LogLevel level, string prefix) {
      _level = level;
      _prefix = prefix;
    }

    /// <summary>The <see cref="Quantum.Log.CreateLogStreamDelegate"/>: one stream per level, debug and trace lines prefixed.</summary>
    public static LogStream Create(LogLevel level, LogFlags flags, TraceChannels channel) {
      var prefix = (flags & LogFlags.Trace) != 0 ? $"[TRACE {channel}] " : (flags & LogFlags.Debug) != 0 ? "[DEBUG] " : "";
      return new QuantumTestLogStream(level, prefix);
    }

    public override void Log(string message) {
      QuantumTestLog.Write(_level, _prefix + message);
    }

    public override void Log(Exception error) {
      QuantumTestLog.Write(_level, _prefix + error);
    }

    public override void Log(string message, Exception error) {
      QuantumTestLog.Write(_level, $"{_prefix}{message}{Environment.NewLine}{error}");
    }

    public override void Log(ILogSource source, string message, Exception error) {
      Log(message, error);
    }
  }
}
