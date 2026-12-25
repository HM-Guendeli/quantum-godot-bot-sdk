namespace Quantum {
  using System;
  using System.Threading.Tasks;
  using Godot;
  using Photon.Deterministic;

  /// <summary>
  /// The Quantum session runner for Godot, ported from Unity's <c>QuantumRunner</c>. <see cref="GodotRunnerFactory"/>
  /// creates it together with its <see cref="QuantumRunnerNode"/>, a child of <see cref="QuantumRuntime"/> that pumps it
  /// from <c>_Process</c>; <see cref="OnShutdown"/> frees that node. A runner is never reused.
  /// <para>
  /// Code after <c>await StartGameAsync(...)</c> runs inside <c>Service()</c> with <see cref="SessionRunner.State"/>
  /// already <see cref="SessionRunner.SessionState.Running"/>: adding players or shutting down there is safe. In a
  /// local session <see cref="CallbackGameStarted"/> fires before the await returns, so subscribe to it before the call.
  /// </para>
  /// Main thread only.
  /// </summary>
  public sealed class QuantumRunner : SessionRunner {
    internal QuantumRunner() {
      Node = new QuantumRunnerNode(this);
    }

    /// <summary>The game, or <see langword="null"/> before the start and after the shutdown.</summary>
    public QuantumGame Game => (QuantumGame)DeterministicGame;

    /// <summary>The node that pumps this runner; freed when the runner shuts down.</summary>
    public QuantumRunnerNode Node { get; }

    /// <summary>
    /// The Realtime client of an online session (<see cref="QuantumNetworkCommunicator.NetworkClient"/> of the runner's
    /// <see cref="SessionRunner.Communicator"/>), or <see langword="null"/> in a local session or a replay, as Unity's
    /// <c>QuantumRunner.NetworkClient</c>.
    /// </summary>
    public Photon.Realtime.RealtimeClient NetworkClient => (Communicator as QuantumNetworkCommunicator)?.NetworkClient;

    /// <summary>The first running runner (<see cref="SessionRunner.IsRunning"/>), or <see langword="null"/>.</summary>
    public static QuantumRunner Default {
      get {
        var runtime = QuantumRuntime.Instance;
        if (runtime == null) {
          return null;
        }
        for (int i = 0, count = runtime.GetChildCount(); i < count; ++i) {
          if (runtime.GetChild(i) is QuantumRunnerNode { Runner: { IsRunning: true } runner }) {
            return runner;
          }
        }
        return null;
      }
    }

    /// <summary>
    /// The runner of <paramref name="game"/> (Unity's <c>FindRunner</c>), or <see langword="null"/> when no runner under
    /// <see cref="QuantumRuntime"/> runs it. Walks the runner nodes: call it once and keep the result.
    /// </summary>
    internal static QuantumRunner FindRunner(QuantumGame game) {
      var runtime = QuantumRuntime.Instance;
      if (runtime == null || game == null) {
        return null;
      }
      for (int i = 0, count = runtime.GetChildCount(); i < count; ++i) {
        if (runtime.GetChild(i) is QuantumRunnerNode { Runner: { } runner } && runner.Game == game) {
          return runner;
        }
      }
      return null;
    }

    /// <summary>
    /// Sets the game's prediction area to the prediction area nodes' before <c>Service()</c>: the sphere around the
    /// <see cref="PredictionArea3D"/> nodes (<see cref="QuantumGame.SetPredictionArea(FPVector3, FP)"/>), or with none
    /// the circle around the <see cref="PredictionArea2D"/> nodes (<see cref="QuantumGame.SetPredictionArea(FPVector2, FP)"/>).
    /// With no area node it leaves the game's area as it is: Quantum's default, or what the game set itself. The runner
    /// reads the nodes, so their process priority does not matter. Allocates nothing.
    /// </summary>
    internal void SetPredictionAreaFromNodes() {
      var game = Game;
      if (game == null) {
        return;
      }
      if (PredictionArea3D.TryGetPredictionArea(out var center, out var radius)) {
        game.SetPredictionArea(center, radius);
      } else if (PredictionArea2D.TryGetPredictionArea(out var center2D, out var radius2D)) {
        game.SetPredictionArea(center2D, radius2D);
      }
    }

    /// <summary>
    /// Restores Quantum's default prediction area, which culls nothing (a sphere of <see cref="FP.UseableMax"/> at the
    /// origin, as <c>FrameContext</c> sets it), on the game of every runner under <see cref="QuantumRuntime"/>: the last
    /// prediction area node of a kind left the tree. Allocates nothing.
    /// </summary>
    internal static void ResetPredictionAreas() {
      var runtime = QuantumRuntime.Instance;
      if (runtime == null) {
        return;
      }
      for (int i = 0, count = runtime.GetChildCount(); i < count; ++i) {
        if (runtime.GetChild(i) is QuantumRunnerNode { Runner.Game: { } game }) {
          game.SetPredictionArea(FPVector3.Zero, FP.UseableMax);
        }
      }
    }

    /// <summary>
    /// Creates and starts a runner synchronously (<see cref="SessionRunner.Start"/>); for replays and tests, where no
    /// player is added. Fill <paramref name="arguments"/> with an <c>Init*</c> method of <see cref="QuantumRunnerExtensions"/>.
    /// </summary>
    public static QuantumRunner StartGame(Arguments arguments) {
      return (QuantumRunner)Start(arguments);
    }

    /// <summary>
    /// Creates a runner and completes once its session runs (<see cref="SessionRunner.StartAsync"/>); for local and
    /// online play. Fill <paramref name="arguments"/> with an <c>Init*</c> method of <see cref="QuantumRunnerExtensions"/>.
    /// The continuation runs inside <c>Service()</c> with <see cref="SessionRunner.State"/> already
    /// <see cref="SessionRunner.SessionState.Running"/>.
    /// </summary>
    public static async Task<QuantumRunner> StartGameAsync(Arguments arguments) {
      return (QuantumRunner)await StartAsync(arguments);
    }

    /// <summary>Disposes the node's <see cref="QuantumRunnerNode.Monitors"/> and frees <see cref="Node"/>.</summary>
    protected override void OnShutdown(ShutdownArgs args) {
      Node.DisposeMonitors();
      if (GodotObject.IsInstanceValid(Node)) {
        Node.QueueFree();
      }
    }

    /// <summary>
    /// Whether <c>Service()</c> threw: Quantum logged the exception and shut the runner down with
    /// <see cref="ShutdownCause.Error"/>. Set by <see cref="QuantumRunnerNode"/>, which then stops pumping.
    /// </summary>
    internal bool ServiceFailed { get; set; }

    /// <summary>
    /// The largest step <see cref="SimulationUpdateTime.EngineUnscaledCappedDeltaTime"/> passes in one frame:
    /// <c>Engine.MaxPhysicsStepsPerFrame / Engine.PhysicsTicksPerSecond</c>, the cap Godot puts on its own frame step
    /// (and so on the process delta), as Unity caps with <c>Time.maximumDeltaTime</c>.
    /// </summary>
    internal static double MaxDeltaTime => (double)Engine.MaxPhysicsStepsPerFrame / Engine.PhysicsTicksPerSecond;

    /// <summary>
    /// Services the session with the delta time that <see cref="SessionRunner.DeltaTimeType"/> selects (Unity's
    /// <c>QuantumRunner.Update</c>): Quantum's own stopwatch for <see cref="SimulationUpdateTime.Default"/>,
    /// otherwise <see cref="DeltaTime"/>, after setting the prediction area nodes' area
    /// (<see cref="SetPredictionAreaFromNodes"/>). A value that is not a <see cref="SimulationUpdateTime"/>, set after the
    /// start, logs an error and shuts the runner down.
    /// </summary>
    /// <param name="processDelta">Godot's process delta of this frame.</param>
    /// <param name="realDelta">The real time since the previous frame, in seconds.</param>
    internal void Update(double processDelta, double realDelta) {
      if (!IsSupported(DeltaTimeType)) {
        var message = UnsupportedDeltaTimeMessage(DeltaTimeType);
        Log.Error(message);
        Shutdown(ShutdownCause.Error, message);
        return;
      }
      SetPredictionAreaFromNodes();
      if (DeltaTimeType == SimulationUpdateTime.Default) {
        Service();
      } else {
        Service(DeltaTime(DeltaTimeType, processDelta, realDelta));
      }
    }

    /// <summary>
    /// The step an engine time source gives for one frame, as Unity's <c>Time</c> sources do:
    /// <see cref="SimulationUpdateTime.EngineDeltaTime"/> Godot's process delta (scaled by <c>Engine.TimeScale</c>,
    /// capped by Godot at <see cref="MaxDeltaTime"/> times the scale), <see cref="SimulationUpdateTime.EngineUnscaledDeltaTime"/>
    /// the real time since the previous frame (Godot's own advice for real-world time), and
    /// <see cref="SimulationUpdateTime.EngineUnscaledCappedDeltaTime"/> that capped at <see cref="MaxDeltaTime"/>.
    /// </summary>
    internal static double DeltaTime(SimulationUpdateTime deltaTimeType, double processDelta, double realDelta) {
      return deltaTimeType switch {
        SimulationUpdateTime.EngineUnscaledDeltaTime => realDelta,
        SimulationUpdateTime.EngineUnscaledCappedDeltaTime => Math.Min(realDelta, MaxDeltaTime),
        _ => processDelta,
      };
    }

    /// <summary>Whether <paramref name="deltaTimeType"/> is a <see cref="SimulationUpdateTime"/> the runner maps.</summary>
    internal static bool IsSupported(SimulationUpdateTime deltaTimeType) {
      return deltaTimeType is SimulationUpdateTime.Default or SimulationUpdateTime.EngineDeltaTime
        or SimulationUpdateTime.EngineUnscaledDeltaTime or SimulationUpdateTime.EngineUnscaledCappedDeltaTime;
    }

    internal static string UnsupportedDeltaTimeMessage(SimulationUpdateTime deltaTimeType) {
      return $"DeltaTimeType {deltaTimeType} is not a SimulationUpdateTime value.";
    }
  }
}
