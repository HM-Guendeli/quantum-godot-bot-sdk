namespace Quantum {
  using System;
  using System.Globalization;
  using System.Text;
  using Godot;
  using Photon.Deterministic;

  /// <summary>
  /// The stats overlay (<c>QuantumStats.tscn</c>), the port of Unity's <c>QuantumStats</c> and <c>QuantumMemoryStats</c>
  /// panels: the session of <see cref="QuantumRunner.Default"/>, read every frame. Samples go into one-second
  /// <see cref="SmoothedValue"/> buffers every frame without allocating; the labels and <c>GetMemoryStats()</c> refresh
  /// at 10 Hz. The online values (ping, input offset, region, bytes in and out) show <c>n/a</c> without a connected
  /// <see cref="QuantumRunner.NetworkClient"/>. The header button collapses it to one line with frame and ping. It has no
  /// debug-only gate, so it also works in release exports, and it processes while the tree is paused, as the runner does.
  /// Main thread only.
  /// </summary>
  public partial class QuantumStats : CanvasLayer {
    /// <summary>The time between two refreshes of the labels, in microseconds (10 Hz, Unity's <c>UiRefreshIntervalSec</c>).</summary>
    internal const ulong RefreshIntervalUsec = 100_000;

    /// <summary>The time the bandwidth is averaged over, in microseconds (Unity's one-second window).</summary>
    const ulong BandwidthWindowUsec = 1_000_000;

    /// <summary>The time the smoothed values cover, in seconds (Unity's <c>SmoothingTimeSec</c>).</summary>
    const double SmoothingSeconds = 1;

    internal const string NoSessionText = "Quantum: no session";
    internal const string ExpandedHeaderText = "Quantum";
    internal const string NotApplicable = "n/a";

    /// <summary>The row names, one per line of the values label, in the same order as <see cref="AppendValues"/>.</summary>
    internal static readonly string[] RowNames = {
      "Verified frame", "Predicted frame", "Prediction", "Verified frames", "Predicted frames", "Simulation time",
      "Simulation", "Ping", "Input offset", "Region", "Network in", "Network out",
      "Entities", "Entity memory", "Heap memory", "Heap pages", "Pages free", "Pages full", "Pages used",
      "Bytes allocated", "Bytes reserved", "Bytes committed", "Heap usage",
    };

    static readonly string[] ByteUnits = { "B", "KB", "MB", "GB" };

    readonly StringBuilder _text = new StringBuilder(1024);

    Control _values;
    Label _header;
    Label _numbers;
    Godot.Button _toggle;
    bool _collapsed;

    QuantumRunner _runner;
    SmoothedValue _prediction;
    SmoothedValue _verifiedFrames;
    SmoothedValue _predictedFrames;
    SmoothedValue _simulationTime;
    int _previousVerified = -1;
    ulong _nextRefreshUsec;

    long _bandwidthBytesIn;
    long _bandwidthBytesOut;
    ulong _bandwidthStartUsec;
    double _bytesInPerSecond = -1;
    double _bytesOutPerSecond = -1;

    /// <summary>Whether only the header line is shown. Set it in the inspector to start collapsed.</summary>
    [Export]
    public bool Collapsed {
      get => _collapsed;
      set {
        _collapsed = value;
        if (_values != null) {
          ApplyCollapsed();
        }
      }
    }

    /// <summary>The header line: frame and ping when collapsed, the title when expanded, the no-session text without a runner.</summary>
    internal string HeaderText => _header.Text;

    /// <summary>The values, one line per <see cref="RowNames"/> entry.</summary>
    internal string ValuesText => _numbers.Text;

    /// <summary>Whether the values are shown.</summary>
    internal bool ValuesVisible => _values.Visible;

    public override void _Ready() {
      _values = GetNode<Control>("Panel/Box/Values");
      _header = GetNode<Label>("Panel/Box/Header/Line");
      _numbers = GetNode<Label>("Panel/Box/Values/Numbers");
      _toggle = GetNode<Godot.Button>("Panel/Box/Header/Toggle");
      GetNode<Label>("Panel/Box/Values/Names").Text = string.Join('\n', RowNames);
      _toggle.Pressed += Toggle;
      ApplyCollapsed();
    }

    public override void _ExitTree() {
      Bind(null);
    }

    public override void _Process(double delta) {
      Update(Time.GetTicksUsec());
    }

    /// <summary>Collapses or expands the overlay; the header button calls it.</summary>
    public void Toggle() {
      Collapsed = !Collapsed;
    }

    /// <summary>
    /// One frame of the overlay at <paramref name="nowUsec"/> (<see cref="Time.GetTicksUsec"/>): samples the session of
    /// <see cref="QuantumRunner.Default"/> and refreshes the labels when <see cref="RefreshIntervalUsec"/> has passed
    /// since the last refresh. Allocates only when the runner changes and when it refreshes.
    /// </summary>
    internal void Update(ulong nowUsec) {
      var runner = QuantumRunner.Default;
      if (runner != _runner) {
        Bind(runner);
        _nextRefreshUsec = 0;
      }
      var session = runner?.Game?.Session;
      if (session != null) {
        Sample(session);
      }
      if (nowUsec >= _nextRefreshUsec) {
        _nextRefreshUsec = nowUsec + RefreshIntervalUsec;
        Refresh(runner, session, nowUsec);
      }
    }

    void Bind(QuantumRunner runner) {
      _runner = runner;
      _previousVerified = -1;
      _bandwidthStartUsec = 0;
      _bytesInPerSecond = -1;
      _bytesOutPerSecond = -1;
      if (runner == null) {
        _prediction = _verifiedFrames = _predictedFrames = _simulationTime = null;
        return;
      }
      var capacity = Math.Max(1, (int)Math.Ceiling(runner.Game.Session.SessionConfig.UpdateFPS * SmoothingSeconds));
      _prediction = new SmoothedValue(capacity);
      _verifiedFrames = new SmoothedValue(capacity);
      _predictedFrames = new SmoothedValue(capacity);
      _simulationTime = new SmoothedValue(capacity);
    }

    void Sample(DeterministicSession session) {
      var predicted = session.FramePredicted;
      var verified = session.FrameVerified;
      if (predicted != null && verified != null) {
        _prediction.Push(predicted.Number - verified.Number);
        if (_previousVerified >= 0) {
          _verifiedFrames.Push(verified.Number - _previousVerified);
        }
        _previousVerified = verified.Number;
      }
      _predictedFrames.Push(session.PredictedFrames);
      _simulationTime.Push((float)session.Stats.UpdateTime);
    }

    void Refresh(QuantumRunner runner, DeterministicSession session, ulong nowUsec) {
      if (session == null) {
        _header.Text = NoSessionText;
        _values.Visible = false;
        return;
      }
      var client = runner.NetworkClient;
      var online = client != null && client.IsConnected;
      if (online) {
        MeasureBandwidth(client, nowUsec);
      }
      var verifiedNumber = session.FrameVerified?.Number ?? 0;

      if (_collapsed) {
        _text.Clear();
        _text.Append("Frame ").Append(verifiedNumber);
        if (session.IsStalling) {
          _text.Append(" (stalling)");
        }
        if (online) {
          _text.Append("  Ping ").Append(session.Stats.Ping).Append(" ms");
        } else {
          _text.Append("  (local)");
        }
        _header.Text = _text.ToString();
        return;
      }

      _header.Text = ExpandedHeaderText;
      _values.Visible = true;
      _text.Clear();
      AppendValues(runner, session, client, online);
      _numbers.Text = _text.ToString();
    }

    void AppendValues(QuantumRunner runner, DeterministicSession session, Photon.Realtime.RealtimeClient client, bool online) {
      var culture = CultureInfo.InvariantCulture;
      var hasFrames = session.FramePredicted != null && session.FrameVerified != null;

      _text.Append(hasFrames ? session.FrameVerified.Number : 0).Append('\n');
      _text.Append(hasFrames ? session.FramePredicted.Number : 0).Append('\n');
      _text.Append(culture, $"{_prediction.Average:0.00}").Append('\n');
      _text.Append(culture, $"{_verifiedFrames.Average:0.00} ({_verifiedFrames.Min}-{_verifiedFrames.Max})").Append('\n');
      _text.Append(culture, $"{_predictedFrames.Average:0.00} ({_predictedFrames.Min}-{_predictedFrames.Max})").Append('\n');
      _text.Append(culture, $"{_simulationTime.Average * 1000:0.##} ms").Append('\n');
      _text.Append(session.IsStalling ? "Stalling" : "Running").Append('\n');

      if (online) {
        _text.Append(session.Stats.Ping).Append(" ms\n");
        _text.Append(session.Stats.Offset).Append('\n');
        _text.Append(client.CurrentRegion ?? NotApplicable).Append('\n');
        AppendBandwidth(_bytesInPerSecond);
        AppendBandwidth(_bytesOutPerSecond);
      } else {
        for (var i = 0; i < 5; ++i) {
          _text.Append(NotApplicable).Append('\n');
        }
      }

      var frame = runner.Game.Frames.Predicted;
      if (frame == null) {
        for (var i = 0; i < 11; ++i) {
          _text.Append(NotApplicable).Append('\n');
        }
        return;
      }
      var stats = frame.GetMemoryStats();
      var heap = stats.HeapStats;
      _text.Append(stats.EntityCount).Append('\n');
      AppendBytes(stats.EntityTotalMemory, "\n");
      AppendBytes(heap.TotalMemory, "\n");
      _text.Append(heap.TotalPages).Append('\n');
      _text.Append(heap.PagesFree).Append('\n');
      _text.Append(heap.PagesFull).Append('\n');
      _text.Append(heap.PagesUsed).Append('\n');
      AppendBytes(heap.BytesAllocated, "\n");
      AppendBytes(heap.BytesReserved, "\n");
      AppendBytes(heap.BytesCommited, "\n");
      var usage = heap.TotalMemory > 0 ? heap.BytesAllocated * 100.0 / heap.TotalMemory : 0;
      _text.Append(culture, $"{usage:0.00} %");
    }

    /// <summary>
    /// Updates the bytes per second from the peer's traffic totals once at least a second has passed since the window
    /// started, as Unity's overlay does with <c>UseCurrentBandwidth</c>.
    /// </summary>
    void MeasureBandwidth(Photon.Realtime.RealtimeClient client, ulong nowUsec) {
      var stats = client.RealtimePeer.Stats;
      if (_bandwidthStartUsec == 0) {
        _bandwidthStartUsec = nowUsec;
        _bandwidthBytesIn = stats.BytesIn;
        _bandwidthBytesOut = stats.BytesOut;
        return;
      }
      var elapsed = nowUsec - _bandwidthStartUsec;
      if (elapsed < BandwidthWindowUsec) {
        return;
      }
      var seconds = elapsed / 1_000_000.0;
      _bytesInPerSecond = (stats.BytesIn - _bandwidthBytesIn) / seconds;
      _bytesOutPerSecond = (stats.BytesOut - _bandwidthBytesOut) / seconds;
      _bandwidthStartUsec = nowUsec;
      _bandwidthBytesIn = stats.BytesIn;
      _bandwidthBytesOut = stats.BytesOut;
    }

    /// <summary>Appends a bandwidth line; a dash until the first one-second window has passed.</summary>
    void AppendBandwidth(double bytesPerSecond) {
      if (bytesPerSecond < 0) {
        _text.Append("-\n");
      } else {
        AppendBytes(bytesPerSecond, "/s\n");
      }
    }

    /// <summary>Appends a byte count with a binary unit (B, KB, MB, GB), one decimal above bytes.</summary>
    void AppendBytes(double bytes, string suffix) {
      var unit = 0;
      while (bytes >= 1024 && unit < ByteUnits.Length - 1) {
        bytes /= 1024;
        ++unit;
      }
      if (unit == 0) {
        _text.Append(CultureInfo.InvariantCulture, $"{bytes:0} {ByteUnits[unit]}{suffix}");
      } else {
        _text.Append(CultureInfo.InvariantCulture, $"{bytes:0.0} {ByteUnits[unit]}{suffix}");
      }
    }

    void ApplyCollapsed() {
      _toggle.Text = _collapsed ? "+" : "-";
      _values.Visible = !_collapsed && _runner != null;
      _nextRefreshUsec = 0;
    }
  }
}
