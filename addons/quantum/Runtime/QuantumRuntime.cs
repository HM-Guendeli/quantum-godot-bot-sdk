namespace Quantum {
  using System;
  using System.Threading;
  using System.Threading.Tasks;
  using Godot;

  /// <summary>
  /// The Quantum autoload, registered by the Quantum editor plugin. It exists before any scene starts a session and
  /// lives as long as the game: it owns the one main-thread <see cref="System.Threading.Tasks.TaskFactory"/>, which is
  /// also Photon Realtime's (<see cref="Photon.Realtime.AsyncConfig.Global"/>, with a quit token), routes Quantum's and
  /// Realtime's logs to Godot, is the parent of every <see cref="QuantumRunnerNode"/> (so a scene change does not end a
  /// session), removes dead listeners from the global dispatchers and services the global asset database once per
  /// frame. While it is in the tree, <see cref="StartRecordingHandler"/> starts the recording that each runner's
  /// <c>RecordingFlags</c> ask for, and, under a debugger, <see cref="QuantumStateResponder"/> answers the editor's
  /// "Quantum State" panel and <see cref="QuantumFrameDumpSender"/> sends checksum error frame dumps to its "Quantum
  /// Frame Diff" panel. When it leaves the tree at quit, it cancels the quit token, shuts down every runner that is
  /// still running and disposes the asset database.
  /// Main thread only.
  /// </summary>
  public partial class QuantumRuntime : Node {
    IDisposable _startRecording;
    CancellationTokenSource _quit;
    QuantumStateResponder _stateResponder;
    QuantumFrameDumpSender _frameDumpSender;

    /// <summary>The autoload instance, set in <see cref="_Ready"/>; <see langword="null"/> before that.</summary>
    public static QuantumRuntime Instance { get; private set; }

    /// <summary>
    /// The one main-thread task factory, built as Photon Realtime's
    /// <see cref="Photon.Realtime.AsyncConfig.CreateUnityTaskFactory"/>: its tasks and continuations are posted to
    /// Godot's synchronization context and run in the continuation drain after <c>_Process</c>, never alongside
    /// <c>SessionRunner.Service()</c>. The runner factory hands it to every runner, and it is the factory of
    /// <see cref="Photon.Realtime.AsyncConfig.Global"/>, so Realtime's callbacks and continuations run there too.
    /// </summary>
    public TaskFactory TaskFactory { get; private set; }

    /// <summary>
    /// Subscribes <see cref="StartRecordingHandler"/> to <see cref="QuantumCallback.Dispatcher"/>, the dispatcher every
    /// <c>Init</c> sets, as Unity installs its default callback handlers once: every runner records what its
    /// <c>RecordingFlags</c> ask for. Back in the tree after <see cref="_ExitTree"/>, which cancelled Realtime's quit
    /// token, it gives Realtime a new <see cref="Photon.Realtime.AsyncConfig.Global"/> with a fresh quit token. When
    /// <see cref="EngineDebugger.IsActive"/>, it registers the <see cref="QuantumStateResponder"/> of the editor's
    /// "Quantum State" panel and the <see cref="QuantumFrameDumpSender"/> of its "Quantum Frame Diff" panel
    /// (<c>State/README.md</c>); a run without a debugger has neither.
    /// </summary>
    public override void _EnterTree() {
      _startRecording ??= StartRecordingHandler.Subscribe(QuantumCallback.Dispatcher);
      if (EngineDebugger.IsActive()) {
        _stateResponder ??= new QuantumStateResponder(this);
        _stateResponder.Register();
        _frameDumpSender ??= new QuantumFrameDumpSender();
        _frameDumpSender.Register();
      }
      if (TaskFactory != null) {
        ConfigureRealtime();
      }
    }

    /// <summary>
    /// Sets <see cref="Instance"/>, creates <see cref="TaskFactory"/> on the main thread's synchronization context and,
    /// before any Realtime call, sets <see cref="Photon.Realtime.AsyncConfig.Global"/> to a new config with that
    /// factory and a token that <see cref="_ExitTree"/> cancels (DEC-042, DEC-052). Routes Quantum's log through
    /// <see cref="GodotLogStream"/> (<see cref="LogLevel.Info"/> in debug builds, <see cref="LogLevel.Warn"/> in release
    /// builds) and Realtime's <see cref="Photon.Realtime.Log"/> to <see cref="GD.PushError(string)"/> (errors and
    /// exceptions), <see cref="GD.PushWarning(string)"/> and <see cref="GD.Print(string)"/>, which are thread-safe. A
    /// game that wants other log settings initializes either log again after this.
    /// </summary>
    public override void _Ready() {
      Instance = this;
      ProcessMode = ProcessModeEnum.Always;
      TaskFactory = new TaskFactory(
        CancellationToken.None,
        TaskCreationOptions.DenyChildAttach,
        TaskContinuationOptions.DenyChildAttach | TaskContinuationOptions.ExecuteSynchronously,
        TaskScheduler.FromCurrentSynchronizationContext());
      ConfigureRealtime();
      Log.Initialize(OS.IsDebugBuild() ? LogLevel.Info : LogLevel.Warn, GodotLogStream.Create);
      Photon.Realtime.Log.Init(GD.PushError, GD.PushWarning, GD.Print, GD.Print, LogRealtimeException);
    }

    /// <summary>
    /// Removes dead subscriptions from <see cref="QuantumCallback.Dispatcher"/> and <see cref="QuantumEvent.Dispatcher"/>,
    /// so a freed node's subscription to a type that is rarely published does not stay in the list, and services
    /// <see cref="QuantumAssetDB.Global"/> (<see cref="QuantumAssetDB.UpdateGlobal"/>), so an asset another thread asks
    /// for loads by the next frame also while no session runs.
    /// </summary>
    public override void _Process(double delta) {
      QuantumCallback.Dispatcher.RemoveDeadListeners();
      QuantumEvent.Dispatcher.RemoveDeadListeners();
      QuantumAssetDB.UpdateGlobal();
    }

    /// <summary>
    /// Cancels Realtime's quit token first, so Realtime's operations and service tasks stop, then calls
    /// <see cref="SessionRunner.Shutdown"/> on every runner that is not shut down yet, unsubscribes
    /// <see cref="StartRecordingHandler"/>, removes the state inspector's capture and frame dump subscription and disposes
    /// <see cref="QuantumAssetDB.Global"/> if it exists, as Unity disposes its database on disable.
    /// </summary>
    public override void _ExitTree() {
      _quit?.Cancel();
      for (int i = 0, count = GetChildCount(); i < count; ++i) {
        if (GetChild(i) is QuantumRunnerNode { Runner: { } runner } && runner.State != SessionRunner.SessionState.Shutdown) {
          runner.Shutdown();
        }
      }
      _startRecording?.Dispose();
      _startRecording = null;
      _stateResponder?.Unregister();
      _frameDumpSender?.Unregister();
      QuantumAssetDB.DisposeGlobal();
    }

    /// <summary>
    /// Sets <see cref="Photon.Realtime.AsyncConfig.Global"/> to a new config with <see cref="TaskFactory"/> and a new
    /// quit token. The cancelled source of an earlier call is not disposed: its token stays reachable through the old
    /// config, which Realtime tasks still running may hold, and a source without a timer or linked tokens holds nothing
    /// to free.
    /// </summary>
    void ConfigureRealtime() {
      _quit = new CancellationTokenSource();
      Photon.Realtime.AsyncConfig.Global = new Photon.Realtime.AsyncConfig { TaskFactory = TaskFactory, CancellationToken = _quit.Token };
    }

    /// <summary>Realtime's exception log: the prefixed message, then the exception, as one Godot error.</summary>
    static void LogRealtimeException(Exception exception, string message) {
      GD.PushError($"{message}{System.Environment.NewLine}{exception}");
    }
  }
}
