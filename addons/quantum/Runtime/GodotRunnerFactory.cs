namespace Quantum {
  using System;
  using System.Threading.Tasks;
  using Photon.Deterministic;

  /// <summary>
  /// The <see cref="IRunnerFactory"/> for Godot, ported from Unity's <c>QuantumRunnerUnityFactory</c>. It keeps
  /// <see cref="DotNetRunnerFactory"/>'s platform info (<c>NetApplication</c>) and game creation, runs the runner's tasks
  /// on <see cref="QuantumRuntime.TaskFactory"/> (so <c>StartAsync</c> creates the runner on the main thread), creates
  /// every runner with the node that pumps it and services the global asset database after every update.
  /// <c>Init</c> passes <see cref="Default"/> to every runner.
  /// Main thread only.
  /// </summary>
  public sealed class GodotRunnerFactory : DotNetRunnerFactory {
    /// <summary>The factory that <c>Init</c> passes to every runner.</summary>
    public static readonly GodotRunnerFactory Default = new();

    /// <summary>
    /// <see cref="QuantumRuntime.TaskFactory"/>, which is also Photon Realtime's <c>AsyncConfig.Global.TaskFactory</c>, as
    /// Unity's factory returns. Never <see langword="null"/>: without a scheduler Quantum would create
    /// the runner on the thread pool, so a missing <see cref="QuantumRuntime"/> autoload is an error.
    /// </summary>
    public override TaskFactory CreateTaskFactory => Runtime.TaskFactory;

    /// <summary>
    /// <see cref="QuantumAssetDB.UpdateGlobal"/>, as Unity's factory returns <c>QuantumUnityDB.UpdateGlobal</c>:
    /// <c>Service()</c> calls it after every session update, so the global asset database loads what other threads asked
    /// for and completes queued disposals. It does nothing while <see cref="QuantumAssetDB.Global"/> was never created.
    /// </summary>
    public override Action UpdateDB => QuantumAssetDB.UpdateGlobal;

    /// <summary>
    /// Creates a <see cref="QuantumRunner"/> and adds its <see cref="QuantumRunnerNode"/> under
    /// <see cref="QuantumRuntime"/>, so pumping starts right away, while <c>StartAsync</c> is still pending. Quantum calls
    /// it on the main thread (inside <c>Start</c>, or on <see cref="CreateTaskFactory"/> for <c>StartAsync</c>).
    /// </summary>
    /// <exception cref="NotSupportedException"><c>DeltaTimeType</c> is not a <see cref="SimulationUpdateTime"/> value.</exception>
    public override SessionRunner CreateRunner(SessionRunner.Arguments arguments, string defaultRunnerId) {
      if (!QuantumRunner.IsSupported(arguments.DeltaTimeType)) {
        throw new NotSupportedException(QuantumRunner.UnsupportedDeltaTimeMessage(arguments.DeltaTimeType));
      }
      var runtime = Runtime;
      var runner = new QuantumRunner();
      runner.Node.Name = $"QuantumRunner ({(string.IsNullOrEmpty(arguments.RunnerId) ? defaultRunnerId : arguments.RunnerId)})";
      runtime.AddChild(runner.Node);
      return runner;
    }

    /// <summary>
    /// The task runner for threaded systems that <c>Init</c> passes to every session: the only place that names a task
    /// runner type. Quantum's <see cref="DotNetTaskRunner"/> until our own production task runner exists (DEC-041,
    /// DEC-059); swapping it changes only this method.
    /// </summary>
    public static IDeterministicPlatformTaskRunner CreateTaskRunner() => new DotNetTaskRunner();

    static QuantumRuntime Runtime => QuantumRuntime.Instance
      ?? throw new InvalidOperationException("QuantumRuntime is not ready. Enable the Quantum plugin (Project Settings > Plugins), which registers the QuantumRuntime autoload, and start sessions after its _Ready (an autoload listed before it runs first).");
  }
}
