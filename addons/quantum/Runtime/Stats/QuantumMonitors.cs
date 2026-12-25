namespace Quantum {
  using System;
  using System.Collections.Generic;
  using Godot;
  using Quantum.Core;

  /// <summary>
  /// The <c>Quantum/...</c> custom monitors of one runner in the Monitors tab of Godot's debugger (DEC-038). The
  /// <see cref="QuantumRunnerNode"/> creates them when its game starts, in debug builds only, calls <see cref="Sample"/>
  /// after each <c>Service()</c> and disposes them when the runner shuts down. Monitor ids are global and unique, so a
  /// second runner registers none while the first holds them. The averaged values return the average since the last read
  /// and reset, so they assume one reader, the debugger (once per second): game code that reads the ids too splits the
  /// averages. Main thread only: Godot's monitor map has no lock.
  /// </summary>
  public sealed class QuantumMonitors : IDisposable {
    /// <summary>Average <c>Session.Stats.UpdateTime</c> since the last read (<see cref="Performance.MonitorType.Time"/>, seconds).</summary>
    public static readonly StringName SimulationTimeId = "Quantum/Simulation Time";

    /// <summary>Average predicted minus verified frame number since the last read.</summary>
    public static readonly StringName PredictionId = "Quantum/Prediction";

    /// <summary>Sum of <c>Session.PredictedFrames</c> since the last read.</summary>
    public static readonly StringName PredictedFramesId = "Quantum/Predicted Frames";

    /// <summary>Entity count of the predicted frame (<c>GetMemoryStats()</c> on read).</summary>
    public static readonly StringName EntitiesId = "Quantum/Entities";

    /// <summary>Bytes allocated in the predicted frame's heap (<c>GetMemoryStats()</c> on read).</summary>
    public static readonly StringName HeapAllocatedId = "Quantum/Heap Allocated";

    /// <summary>Total memory of the predicted frame's heap (<c>GetMemoryStats()</c> on read).</summary>
    public static readonly StringName HeapTotalId = "Quantum/Heap Total";

    /// <summary>Online only: the deterministic protocol's round-trip time in milliseconds (<c>Session.Stats.Ping</c>).</summary>
    public static readonly StringName RttId = "Quantum/RTT";

    /// <summary>Online only: the input offset in frames (<c>Session.Stats.Offset</c>).</summary>
    public static readonly StringName InputOffsetId = "Quantum/Input Offset";

    /// <summary>Online only: bytes received per second since the last read (Photon peer traffic statistics).</summary>
    public static readonly StringName BytesInId = "Quantum/Bytes In";

    /// <summary>Online only: bytes sent per second since the last read (Photon peer traffic statistics).</summary>
    public static readonly StringName BytesOutId = "Quantum/Bytes Out";

    readonly QuantumRunner _runner;
    readonly List<StringName> _ids = new List<StringName>();

    double _updateTimeSum;
    int _updateTimeCount;
    double _predictionSum;
    int _predictionCount;
    long _predictedFramesSum;

    FrameBase.Stats _memoryStats;
    ulong _memoryStatsFrame = ulong.MaxValue;

    long _bytesIn;
    ulong _bytesInUsec;
    long _bytesOut;
    ulong _bytesOutUsec;

    QuantumMonitors(QuantumRunner runner) {
      _runner = runner;
    }

    /// <summary>
    /// Registers the monitors of <paramref name="runner"/>: the ids of every session, and the online ids when it has a
    /// <see cref="QuantumRunner.NetworkClient"/>. Returns <see langword="null"/> and registers nothing when another
    /// runner holds the ids.
    /// </summary>
    public static QuantumMonitors TryCreate(QuantumRunner runner) {
      if (Performance.HasCustomMonitor(SimulationTimeId)) {
        return null;
      }
      var monitors = new QuantumMonitors(runner);
      monitors.Add(SimulationTimeId, Callable.From(monitors.ReadSimulationTime), Performance.MonitorType.Time);
      monitors.Add(PredictionId, Callable.From(monitors.ReadPrediction), Performance.MonitorType.Quantity);
      monitors.Add(PredictedFramesId, Callable.From(monitors.ReadPredictedFrames), Performance.MonitorType.Quantity);
      monitors.Add(EntitiesId, Callable.From(monitors.ReadEntities), Performance.MonitorType.Quantity);
      monitors.Add(HeapAllocatedId, Callable.From(monitors.ReadHeapAllocated), Performance.MonitorType.Memory);
      monitors.Add(HeapTotalId, Callable.From(monitors.ReadHeapTotal), Performance.MonitorType.Memory);
      var client = runner.NetworkClient;
      if (client != null) {
        var now = Time.GetTicksUsec();
        monitors._bytesIn = client.RealtimePeer.Stats.BytesIn;
        monitors._bytesOut = client.RealtimePeer.Stats.BytesOut;
        monitors._bytesInUsec = now;
        monitors._bytesOutUsec = now;
        monitors.Add(RttId, Callable.From(monitors.ReadRtt), Performance.MonitorType.Quantity);
        monitors.Add(InputOffsetId, Callable.From(monitors.ReadInputOffset), Performance.MonitorType.Quantity);
        monitors.Add(BytesInId, Callable.From(monitors.ReadBytesIn), Performance.MonitorType.Memory);
        monitors.Add(BytesOutId, Callable.From(monitors.ReadBytesOut), Performance.MonitorType.Memory);
      }
      return monitors;
    }

    /// <summary>Adds this update's values to the averages and the predicted frame sum. Allocates nothing.</summary>
    public void Sample() {
      var session = _runner.Game?.Session;
      if (session?.FramePredicted == null || session.FrameVerified == null) {
        return;
      }
      _updateTimeSum += session.Stats.UpdateTime;
      ++_updateTimeCount;
      _predictionSum += session.FramePredicted.Number - session.FrameVerified.Number;
      ++_predictionCount;
      _predictedFramesSum += session.PredictedFrames;
    }

    /// <summary>Removes the monitors this object registered.</summary>
    public void Dispose() {
      foreach (var id in _ids) {
        Performance.RemoveCustomMonitor(id);
      }
      _ids.Clear();
    }

    void Add(StringName id, Callable callable, Performance.MonitorType type) {
      Performance.AddCustomMonitor(id, callable, null, type);
      _ids.Add(id);
    }

    double ReadSimulationTime() {
      var average = _updateTimeCount == 0 ? 0 : _updateTimeSum / _updateTimeCount;
      _updateTimeSum = 0;
      _updateTimeCount = 0;
      return average;
    }

    double ReadPrediction() {
      var average = _predictionCount == 0 ? 0 : _predictionSum / _predictionCount;
      _predictionSum = 0;
      _predictionCount = 0;
      return average;
    }

    long ReadPredictedFrames() {
      var sum = _predictedFramesSum;
      _predictedFramesSum = 0;
      return sum;
    }

    int ReadEntities() => MemoryStats().EntityCount;

    int ReadHeapAllocated() => MemoryStats().HeapStats.BytesAllocated;

    int ReadHeapTotal() => MemoryStats().HeapStats.TotalMemory;

    int ReadRtt() => _runner.Game?.Session?.Stats.Ping ?? 0;

    int ReadInputOffset() => _runner.Game?.Session?.Stats.Offset ?? 0;

    double ReadBytesIn() {
      var client = _runner.NetworkClient;
      return client == null ? 0 : PerSecond(client.RealtimePeer.Stats.BytesIn, ref _bytesIn, ref _bytesInUsec);
    }

    double ReadBytesOut() {
      var client = _runner.NetworkClient;
      return client == null ? 0 : PerSecond(client.RealtimePeer.Stats.BytesOut, ref _bytesOut, ref _bytesOutUsec);
    }

    /// <summary>The growth of <paramref name="total"/> per second since the previous call, which it then becomes.</summary>
    static double PerSecond(long total, ref long previousTotal, ref ulong previousUsec) {
      var now = Time.GetTicksUsec();
      var seconds = (now - previousUsec) / 1_000_000.0;
      var rate = seconds > 0 ? (total - previousTotal) / seconds : 0;
      previousTotal = total;
      previousUsec = now;
      return rate;
    }

    /// <summary>
    /// The predicted frame's memory statistics, computed at most once per process frame: the debugger reads the three ids
    /// that need them one after the other, and <c>GetMemoryStats()</c> walks the component sets and the heap.
    /// </summary>
    FrameBase.Stats MemoryStats() {
      var processFrame = Engine.GetProcessFrames();
      if (processFrame != _memoryStatsFrame) {
        var frame = _runner.Game?.Frames.Predicted;
        _memoryStats = frame == null ? default : frame.GetMemoryStats();
        _memoryStatsFrame = processFrame;
      }
      return _memoryStats;
    }
  }
}
