namespace Quantum {
  using System;
  using System.Collections.Generic;

  /// <summary>
  /// Compares the checksums a session computes with a recorded <see cref="ChecksumFile"/>: Quantum's own check
  /// (<c>QuantumGame.StartVerifyingChecksums</c>) only logs a mismatch. Subscribes to
  /// <see cref="CallbackChecksumComputed"/> on the dispatcher of the one session it verifies; a computed checksum whose
  /// frame the file does not hold is not compared. Godot-free, used by the .NET tests and the Godot harness alike.
  /// Not thread-safe: the callbacks run on the thread that calls <c>SessionRunner.Service()</c>.
  /// </summary>
  /// <example><code>
  /// using var matcher = new ChecksumMatcher(arguments.CallbackDispatcher, replay.Checksums);
  /// // ... run the replay session ...
  /// if (matcher.Passed == false) { Log.Error(matcher.Describe()); }
  /// </code></example>
  public sealed class ChecksumMatcher : IDisposable {
    readonly Dictionary<int, long> _expected;
    IDisposable _subscription;

    /// <summary>
    /// Indexes <paramref name="expected"/> by frame and subscribes to <see cref="CallbackChecksumComputed"/>.
    /// </summary>
    /// <param name="callbacks">The callback dispatcher of the session to verify (<c>Arguments.CallbackDispatcher</c>).</param>
    /// <param name="expected">The recorded checksums. A file without entries compares nothing.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="expected"/> holds a frame twice.</exception>
    public ChecksumMatcher(DispatcherBase callbacks, ChecksumFile expected) {
      if (callbacks == null) {
        throw new ArgumentNullException(nameof(callbacks));
      }
      if (expected == null) {
        throw new ArgumentNullException(nameof(expected));
      }

      var entries = expected.Checksums ?? Array.Empty<ChecksumFile.ChecksumEntry>();
      _expected = new Dictionary<int, long>(entries.Length);
      foreach (var entry in entries) {
        if (_expected.TryAdd(entry.Frame, entry.ChecksumAsLong) == false) {
          throw new ArgumentException($"The checksum file holds frame {entry.Frame} twice.", nameof(expected));
        }
      }

      Expected = _expected.Count;
      _subscription = callbacks.SubscribeManual<CallbackChecksumComputed>(OnChecksumComputed);
    }

    /// <summary>The number of recorded checksums.</summary>
    public int Expected { get; }

    /// <summary>The number of computed checksums compared with a recorded one so far.</summary>
    public int Compared { get; private set; }

    /// <summary>The first frame whose checksum differs from the recorded one, or <c>null</c>.</summary>
    public int? FirstMismatchFrame { get; private set; }

    /// <summary>The recorded checksum of <see cref="FirstMismatchFrame"/>.</summary>
    public ulong FirstMismatchExpected { get; private set; }

    /// <summary>The computed checksum of <see cref="FirstMismatchFrame"/>.</summary>
    public ulong FirstMismatchActual { get; private set; }

    /// <summary>At least one checksum was compared and none differed.</summary>
    public bool Passed => Compared > 0 && FirstMismatchFrame == null;

    /// <summary>One line for logs and test failures: the counts and the first mismatch.</summary>
    public string Describe() {
      var result = $"{Compared} of {Expected} recorded checksums compared";
      if (FirstMismatchFrame is { } frame) {
        return $"{result}, first mismatch in frame {frame}: recorded {FirstMismatchExpected}, computed {FirstMismatchActual}";
      }
      return Compared == 0 ? $"{result}: nothing to verify" : $"{result}, all match";
    }

    /// <summary>Unsubscribes; the results stay readable.</summary>
    public void Dispose() {
      _subscription?.Dispose();
      _subscription = null;
    }

    void OnChecksumComputed(CallbackChecksumComputed callback) {
      if (_expected.TryGetValue(callback.Frame, out var recorded) == false) {
        return;
      }

      ++Compared;
      var expected = ChecksumFileHelper.LongToULong(recorded);
      if (expected != callback.Checksum && FirstMismatchFrame == null) {
        FirstMismatchFrame = callback.Frame;
        FirstMismatchExpected = expected;
        FirstMismatchActual = callback.Checksum;
      }
    }
  }
}
