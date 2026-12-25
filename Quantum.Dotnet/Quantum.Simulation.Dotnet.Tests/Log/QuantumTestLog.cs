namespace Quantum {
  using System;
  using System.Collections.Generic;
  using System.IO;
  using System.Text;
  using NUnit.Framework;

  /// <summary>
  /// Quantum's log in the NUnit tests. <see cref="Initialize"/> (called once by <c>Program.cs</c>) routes every
  /// <c>Log</c> line to the output of the running test. A <c>Log.Error</c> or <c>Log.Exception</c> fails that test
  /// (<see cref="QuantumTestLogCheckAttribute"/>) unless the test announced it with <see cref="ExpectError"/> first: a
  /// session logs and survives exceptions from systems, so without this a throwing system goes unnoticed.
  /// Thread-safe: threaded systems and the task runner log from thread-pool threads. Tests that use Quantum's log do not
  /// run in parallel, since <c>Log</c> is global.
  /// </summary>
  public static class QuantumTestLog {
    static readonly object _lock = new();
    static readonly List<string> _unexpected = new();
    static readonly List<string> _expected = new();
    static TextWriter _output;

    /// <summary>Initializes Quantum's log with <see cref="QuantumTestLogStream"/> at <see cref="LogLevel.Info"/>.</summary>
    public static void Initialize() {
      Log.Initialize(LogLevel.Info, QuantumTestLogStream.Create);
    }

    /// <summary>
    /// Announces one error the running test makes Quantum log: the first <c>Log.Error</c> or <c>Log.Exception</c> whose
    /// text contains <paramref name="text"/> (ordinal) does not fail the test. An announcement that no error matches by
    /// the end of the test fails it.
    /// </summary>
    public static void ExpectError(string text) {
      if (string.IsNullOrEmpty(text)) {
        throw new ArgumentException("the expected error text is empty", nameof(text));
      }
      lock (_lock) {
        _expected.Add(text);
      }
    }

    /// <summary>Writes a log line to the test output and records an error line. Called by <see cref="QuantumTestLogStream"/>.</summary>
    internal static void Write(LogLevel level, string text) {
      var line = $"[Quantum {level}] {text}";
      lock (_lock) {
        (_output ?? TestContext.Progress).WriteLine(line);
        if (level == LogLevel.Error && !Excuse(text)) {
          _unexpected.Add(text);
        }
      }
    }

    /// <summary>The running test begins: its log lines go to <paramref name="output"/>.</summary>
    internal static void BeginTest(TextWriter output) {
      lock (_lock) {
        _output = output;
      }
    }

    /// <summary>
    /// The running test ends: returns why it fails (the unexpected errors and the unmet announcements since the previous
    /// test ended) or <see langword="null"/>, and starts over. Lines logged until the next test begins go to the progress
    /// output, and errors among them count for the next test.
    /// </summary>
    internal static string EndTest() {
      lock (_lock) {
        _output = null;
        if (_unexpected.Count == 0 && _expected.Count == 0) {
          return null;
        }
        var failure = new StringBuilder();
        foreach (var error in _unexpected) {
          failure.AppendLine($"Unexpected Quantum error (announce it with QuantumTestLog.ExpectError if it is wanted): {error}");
        }
        foreach (var text in _expected) {
          failure.AppendLine($"Announced Quantum error was not logged: {text}");
        }
        _unexpected.Clear();
        _expected.Clear();
        return failure.ToString();
      }
    }

    /// <summary>Removes the first announcement <paramref name="text"/> contains; caller holds the lock.</summary>
    static bool Excuse(string text) {
      var index = _expected.FindIndex(expected => text.Contains(expected, StringComparison.Ordinal));
      if (index < 0) {
        return false;
      }
      _expected.RemoveAt(index);
      return true;
    }
  }
}
