namespace Quantum {
  using System;
  using Godot;

  /// <summary>
  /// Pumps one <see cref="QuantumRunner"/> from <c>_Process</c>, ported from Unity's <c>QuantumRunnerBehaviour</c>.
  /// <see cref="GodotRunnerFactory"/> creates it as a child of <see cref="QuantumRuntime"/> together with its runner;
  /// the runner frees it when it shuts down. It processes with <see cref="Node.ProcessModeEnum.Always"/>: a paused tree
  /// would otherwise stop an online session and leave a pending <c>StartGameAsync</c> waiting for its timeout. It keeps
  /// the default process priority, so nodes that must run before <c>Service()</c> use a lower one.
  /// Main thread only.
  /// </summary>
  public sealed partial class QuantumRunnerNode : Node {
    internal QuantumRunnerNode(QuantumRunner runner) {
      Runner = runner;
      ProcessMode = ProcessModeEnum.Always;
    }

    /// <summary>The time of the previous frame (<see cref="Time.GetTicksUsec"/>), for the unscaled time sources.</summary>
    ulong _previousFrameUsec;

    /// <summary>The runner this node pumps.</summary>
    public QuantumRunner Runner { get; }

    /// <summary>
    /// The runner's <c>Quantum/...</c> monitors (<c>Runtime/Stats/README.md</c>): created when its game starts, in debug
    /// builds only (<see cref="OS.IsDebugBuild"/>), sampled after each <c>Service()</c>, disposed when the runner shuts
    /// down. <see langword="null"/> before the start, in release builds and when another runner holds the monitor ids.
    /// </summary>
    internal QuantumMonitors Monitors { get; private set; }

    /// <summary>Whether the node has tried to create <see cref="Monitors"/>: it tries once, when the game first runs.</summary>
    bool _monitorsTried;

    public override void _EnterTree() {
      _previousFrameUsec = Time.GetTicksUsec();
    }

    /// <summary>
    /// Services the runner (<c>Service()</c> or <c>Service(step)</c>, by its <see cref="SessionRunner.DeltaTimeType"/>)
    /// until it is shut down, then samples the <see cref="Monitors"/>, which it creates when the game first runs. When the
    /// simulation throws, <c>Service()</c> has already logged the exception and shut the runner down with
    /// <see cref="ShutdownCause.Error"/>; the node then marks the runner (<see cref="QuantumRunner.ServiceFailed"/>), stops
    /// pumping and does not log it again.
    /// </summary>
    public override void _Process(double delta) {
      var now = Time.GetTicksUsec();
      var realDelta = (now - _previousFrameUsec) / 1_000_000.0;
      _previousFrameUsec = now;
      if (Runner.ServiceFailed || Runner.State == SessionRunner.SessionState.Shutdown) {
        return;
      }
      try {
        Runner.Update(delta, realDelta);
      } catch (Exception) when (Runner.State is SessionRunner.SessionState.ShuttingDown or SessionRunner.SessionState.Shutdown) {
        Runner.ServiceFailed = true;
        return;
      }
      if (!_monitorsTried && Runner.IsRunning) {
        _monitorsTried = true;
        if (OS.IsDebugBuild()) {
          Monitors = QuantumMonitors.TryCreate(Runner);
        }
      }
      Monitors?.Sample();
    }

    /// <summary>Removes the <see cref="Monitors"/>; called by the runner when it shuts down.</summary>
    internal void DisposeMonitors() {
      Monitors?.Dispose();
      Monitors = null;
    }
  }
}
