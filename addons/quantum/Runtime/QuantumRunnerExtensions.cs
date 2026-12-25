namespace Quantum {
  using System;
  using Photon.Deterministic;
  using Photon.Realtime;

  /// <summary>
  /// Fills <see cref="SessionRunner.Arguments"/> for Godot, ported from Unity's <c>QuantumRunnerExtensions</c>. The
  /// caller passes complete configs: unlike Unity, nothing searches the scene for a map or loads default configs, and
  /// <c>Arguments.Validate()</c> reports what is missing when the session starts. Without a resource manager of the
  /// caller's, the session loads its assets from the game's <c>.tres</c> files (<see cref="QuantumAssetDB.Global"/>).
  /// Legacy frame copies are never enabled (only <c>Frames.Verified</c> and <c>Frames.Predicted</c> exist). Using these
  /// methods is optional; every argument can be set by hand. Main thread: the first use creates the asset database.
  /// </summary>
  /// <example><code>
  /// var arguments = new SessionRunner.Arguments { DeltaTimeType = SimulationUpdateTime.EngineDeltaTime };
  /// arguments.InitForLocal(runtimeConfig, sessionConfig);
  /// var runner = await QuantumRunner.StartGameAsync(arguments);   // State is already Running here
  /// runner.Game.AddPlayer(0, new RuntimePlayer());
  /// </code></example>
  public static class QuantumRunnerExtensions {
    /// <summary>
    /// Sets what every Godot session uses: a new <see cref="QuantumStandardJsonSerializer"/>, the global
    /// <see cref="QuantumCallback.Dispatcher"/> and <see cref="QuantumEvent.Dispatcher"/>,
    /// the resource manager, <see cref="GodotRunnerFactory.Default"/>, the task runner of
    /// <see cref="GodotRunnerFactory.CreateTaskRunner"/>, <c>PlayerCount = Input.MAX_COUNT</c> and both configs.
    /// </summary>
    /// <param name="arguments">Arguments to fill.</param>
    /// <param name="runtimeConfig">The complete runtime config (simulation config, systems config and map set as needed).</param>
    /// <param name="sessionConfig">The deterministic session config.</param>
    /// <param name="resourceManager">
    /// The assets of the session, or <see langword="null"/> for <see cref="QuantumAssetDB.Global"/>, the game's
    /// <c>.tres</c> files. The runner does not dispose it.
    /// </param>
    /// <returns>The modified arguments.</returns>
    public static ref SessionRunner.Arguments Init(this ref SessionRunner.Arguments arguments, RuntimeConfig runtimeConfig,
      DeterministicSessionConfig sessionConfig, IResourceManager resourceManager = null) {
      return ref arguments.Init(runtimeConfig, sessionConfig, resourceManager ?? QuantumAssetDB.Global, new QuantumStandardJsonSerializer());
    }

    /// <summary>
    /// <see cref="Init(ref SessionRunner.Arguments, RuntimeConfig, DeterministicSessionConfig, IResourceManager)"/> for
    /// a local simulation (<see cref="DeterministicGameMode.Local"/>).
    /// </summary>
    public static ref SessionRunner.Arguments InitForLocal(this ref SessionRunner.Arguments arguments, RuntimeConfig runtimeConfig,
      DeterministicSessionConfig sessionConfig, IResourceManager resourceManager = null) {
      arguments.Init(runtimeConfig, sessionConfig, resourceManager);
      arguments.GameMode = DeterministicGameMode.Local;
      return ref arguments;
    }

    /// <summary>
    /// <see cref="Init(ref SessionRunner.Arguments, RuntimeConfig, DeterministicSessionConfig, IResourceManager)"/> for
    /// an online session (<see cref="DeterministicGameMode.Multiplayer"/>), as Unity's <c>InitForMultiplayer</c>: sets
    /// <see cref="SessionRunner.Arguments.ClientId"/> and a new <see cref="QuantumNetworkCommunicator"/> over
    /// <paramref name="client"/>. <see cref="QuantumOnline.ConnectAndStartAsync"/> calls it after matchmaking.
    /// </summary>
    /// <param name="arguments">Arguments to fill.</param>
    /// <param name="runtimeConfig">The complete runtime config.</param>
    /// <param name="sessionConfig">The deterministic session config.</param>
    /// <param name="client">The Realtime client, in a room (<c>MatchmakingExtensions.ConnectToRoomAsync</c>).</param>
    /// <param name="clientId">The client id, unique per client of the room (the plugin rejects duplicates).</param>
    /// <param name="clientShutdownOption">What the runner's shutdown does to the connection; by default it disconnects the client.</param>
    /// <param name="resourceManager">
    /// The assets of the session, or <see langword="null"/> for <see cref="QuantumAssetDB.Global"/>, the game's
    /// <c>.tres</c> files. The runner does not dispose it.
    /// </param>
    /// <returns>The modified arguments.</returns>
    public static ref SessionRunner.Arguments InitForMultiplayer(this ref SessionRunner.Arguments arguments, RuntimeConfig runtimeConfig,
      DeterministicSessionConfig sessionConfig, RealtimeClient client, string clientId,
      ShutdownConnectionOptions clientShutdownOption = ShutdownConnectionOptions.Disconnect, IResourceManager resourceManager = null) {
      arguments.Init(runtimeConfig, sessionConfig, resourceManager);
      arguments.ClientId = clientId;
      arguments.GameMode = DeterministicGameMode.Multiplayer;
      arguments.Communicator = new QuantumNetworkCommunicator(client, clientShutdownOption);
      return ref arguments;
    }

    /// <summary>
    /// Fills the arguments to play <paramref name="replayFile"/> (<see cref="DeterministicGameMode.Replay"/>), with the
    /// replay's runtime config, session config, initial frame and input. A replay without recorded input fails
    /// <c>Arguments.Validate()</c> at start.
    /// </summary>
    /// <param name="arguments">Arguments to fill.</param>
    /// <param name="replayFile">The replay.</param>
    /// <param name="resourceManager">
    /// The assets of the session, used unless <paramref name="useReplayAssets"/> is set; <see langword="null"/> for
    /// <see cref="QuantumAssetDB.Global"/>, the game's <c>.tres</c> files.
    /// </param>
    /// <param name="useReplayAssets">
    /// Use the copy of the asset database stored in the replay instead; that copy is disposed when the runner shuts
    /// down. Unity uses it whenever the replay has one; here only on request, so a replay can also check the game's own
    /// assets.
    /// </param>
    /// <returns>The modified arguments.</returns>
    /// <exception cref="ArgumentException"><paramref name="useReplayAssets"/> is set and the replay has no asset copy.</exception>
    public static ref SessionRunner.Arguments InitForReplay(this ref SessionRunner.Arguments arguments, QuantumReplayFile replayFile,
      IResourceManager resourceManager = null, bool useReplayAssets = false) {
      if (replayFile == null) {
        throw new ArgumentNullException(nameof(replayFile));
      }
      var serializer = new QuantumStandardJsonSerializer();
      var runtimeConfig = serializer.ConfigFromByteArray<RuntimeConfig>(replayFile.RuntimeConfigData.Decode(), compressed: true);
      ResourceManagerStatic replayResourceManager = null;
      if (useReplayAssets) {
        var assets = replayFile.AssetDatabaseData?.Decode();
        if (assets == null || assets.Length == 0) {
          throw new ArgumentException("The replay has no copy of the asset database.", nameof(useReplayAssets));
        }
        replayResourceManager = new ResourceManagerStatic(serializer.AssetsFromByteArray(assets));
      }
      arguments.Init(runtimeConfig, replayFile.DeterministicConfig, replayResourceManager ?? resourceManager ?? QuantumAssetDB.Global, serializer);

      arguments.ReplayProvider = replayFile.CreateInputProvider();
      arguments.GameMode = DeterministicGameMode.Replay;
      arguments.PlayerCount = replayFile.DeterministicConfig.PlayerCount;
      arguments.InitialTick = replayFile.InitialTick;
      arguments.FrameData = replayFile.InitialFrameData;
      if (replayResourceManager != null) {
        arguments.ShutdownCallback += _ => replayResourceManager.Dispose();
      }

      return ref arguments;
    }

    static ref SessionRunner.Arguments Init(this ref SessionRunner.Arguments arguments, RuntimeConfig runtimeConfig,
      DeterministicSessionConfig sessionConfig, IResourceManager resourceManager, IAssetSerializer serializer) {
      arguments.AssetSerializer = serializer;
      arguments.CallbackDispatcher = QuantumCallback.Dispatcher;
      arguments.EventDispatcher = QuantumEvent.Dispatcher;
      arguments.PlayerCount = Input.MAX_COUNT;
      arguments.ResourceManager = resourceManager;
      arguments.RunnerFactory = GodotRunnerFactory.Default;
      arguments.TaskRunner = GodotRunnerFactory.CreateTaskRunner();
      arguments.SessionConfig = sessionConfig;
      arguments.RuntimeConfig = runtimeConfig;
      return ref arguments;
    }
  }
}
