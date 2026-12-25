namespace Quantum {
  using System;
  using System.Collections.Generic;
  using System.Security.Cryptography;
  using System.Text;
  using System.Threading;
  using System.Threading.Tasks;
  using Photon.Realtime;

  /// <summary>
  /// The optional connect-and-start convenience method (DEC-044): matchmaking with Photon Realtime's public API as
  /// shipped, then the online start of Unity's integration (<c>QuantumStartUIConnection.ConnectAsync</c>). A game may
  /// call <c>MatchmakingExtensions.ConnectToRoomAsync</c>, <see cref="QuantumRunnerExtensions.InitForMultiplayer"/> and
  /// <see cref="QuantumRunner.StartGameAsync"/> itself instead. Main thread only: every Realtime callback and
  /// continuation runs on Godot's main thread through <see cref="AsyncConfig.Global"/>, which
  /// <see cref="QuantumRuntime"/> sets.
  /// </summary>
  /// <example><code>
  /// var arguments = new SessionRunner.Arguments { RuntimeConfig = runtimeConfig, SessionConfig = sessionConfig };
  /// var runner = await QuantumOnline.ConnectAndStartAsync(serverSettings, arguments, new[] { new RuntimePlayer() });
  /// // Here State is already Running, as after StartGameAsync.
  /// ...
  /// await runner.ShutdownAsync();   // also disconnects the client
  /// </code></example>
  public static class QuantumOnline {
    /// <summary>The Photon server plugin that runs Quantum's online sessions.</summary>
    public const string PluginName = "QuantumPlugin";

    /// <summary>The start of every <see cref="GetUserId"/> result.</summary>
    public const string UserIdPrefix = "quantum-user-";

    /// <summary>
    /// Connects to a Photon room and starts an online session in it, in five steps:
    /// <list type="number">
    /// <item>builds <see cref="MatchmakingArguments"/> from <paramref name="serverSettings"/>, the room name and the client id;</item>
    /// <item>awaits <c>MatchmakingExtensions.ConnectToRoomAsync</c>;</item>
    /// <item>opens a <see cref="ConnectionServiceScope"/>, which services the client until the session runs;</item>
    /// <item>calls <see cref="QuantumRunnerExtensions.InitForMultiplayer"/> and awaits <see cref="QuantumRunner.StartGameAsync"/>;</item>
    /// <item>calls <c>Game.AddPlayer(slot, players[slot])</c> for each local player.</item>
    /// </list>
    /// As after <see cref="QuantumRunner.StartGameAsync"/>, the caller's code after the await runs inside
    /// <c>Service()</c> with <see cref="SessionRunner.State"/> already <see cref="SessionRunner.SessionState.Running"/>;
    /// <see cref="SessionRunner.ShutdownAsync"/> also waits for the disconnect.
    /// <para>
    /// On a failure, a timeout or a cancellation it closes the scope, shuts down a runner that has started, disconnects
    /// the client and rethrows the exception: no runner and no connection are left.
    /// </para>
    /// </summary>
    /// <param name="serverSettings">The connection and room settings, with the AppId (or <c>QUANTUM_APP_ID</c>).</param>
    /// <param name="arguments">
    /// The session: <see cref="SessionRunner.Arguments.RuntimeConfig"/> and <see cref="SessionRunner.Arguments.SessionConfig"/>
    /// are required, <see cref="SessionRunner.Arguments.ResourceManager"/> is optional (<see langword="null"/> for
    /// <see cref="QuantumAssetDB.Global"/>). Every value <see cref="QuantumRunnerExtensions.InitForMultiplayer"/> sets is
    /// replaced (serializer, dispatchers, runner factory, task runner, <c>PlayerCount</c>, game mode, client id,
    /// communicator); everything else is kept, such as <see cref="SessionRunner.Arguments.DeltaTimeType"/>,
    /// <see cref="SessionRunner.Arguments.RecordingFlags"/> and <see cref="SessionRunner.Arguments.StartGameTimeoutInSeconds"/>.
    /// Its <see cref="SessionRunner.Arguments.CancellationToken"/> cancels matchmaking and start.
    /// </param>
    /// <param name="players">The local players, added to slots 0..n-1 in this order; none for a spectator.</param>
    /// <param name="roomName">The room to join or create; <see langword="null"/> joins a random room or creates one.</param>
    /// <param name="clientId">
    /// The client id, a secret of this client: <see langword="null"/> for a new GUID. The Photon <c>UserId</c>, which
    /// the room shows to every client, is <see cref="GetUserId"/> of it.
    /// </param>
    /// <param name="client">
    /// The Realtime client to connect, for a caller that subscribes to its callbacks first; <see langword="null"/> for a
    /// new one. On failure it is disconnected; after a start, the runner's shutdown disconnects it.
    /// </param>
    /// <returns>The started runner.</returns>
    /// <exception cref="ArgumentException">An argument is missing or invalid; nothing was connected.</exception>
    /// <exception cref="InvalidOperationException">The settings have no AppId (<see cref="QuantumServerSettings.CreateAppSettings"/>); nothing was connected.</exception>
    public static async Task<QuantumRunner> ConnectAndStartAsync(QuantumServerSettings serverSettings, SessionRunner.Arguments arguments,
      IReadOnlyList<RuntimePlayer> players, string roomName = null, string clientId = null, RealtimeClient client = null) {
      if (serverSettings == null) {
        throw new ArgumentNullException(nameof(serverSettings));
      }
      if (arguments.RuntimeConfig is not RuntimeConfig runtimeConfig || arguments.SessionConfig == null) {
        throw new ArgumentException($"Set {nameof(SessionRunner.Arguments.RuntimeConfig)} (a {nameof(RuntimeConfig)}) and {nameof(SessionRunner.Arguments.SessionConfig)}.", nameof(arguments));
      }
      CheckPlayers(players);
      if (clientId != null && string.IsNullOrWhiteSpace(clientId)) {
        throw new ArgumentException("The client id is empty; pass null for a new one.", nameof(clientId));
      }
      clientId ??= Guid.NewGuid().ToString();

      using var cancellation = arguments.CancellationToken.CanBeCanceled
        ? CancellationTokenSource.CreateLinkedTokenSource(AsyncConfig.Global.CancellationToken, arguments.CancellationToken)
        : null;
      var asyncConfig = cancellation == null ? AsyncConfig.Global : CopyOf(AsyncConfig.Global, cancellation.Token);
      var matchmaking = CreateMatchmakingArguments(serverSettings, roomName, clientId, asyncConfig);
      client ??= new RealtimeClient();
      matchmaking.NetworkClient = client;

      ConnectionServiceScope scope = null;
      QuantumRunner runner = null;
      try {
        await MatchmakingExtensions.ConnectToRoomAsync(matchmaking);
        scope = new ConnectionServiceScope(client, asyncConfig);
        arguments.InitForMultiplayer(runtimeConfig, arguments.SessionConfig, client, clientId, resourceManager: arguments.ResourceManager);
        runner = await QuantumRunner.StartGameAsync(arguments);
        for (var slot = 0; slot < players.Count; ++slot) {
          runner.Game.AddPlayer(slot, players[slot]);
        }
        return runner;
      } catch (Exception) {
        scope?.Dispose();
        scope = null;
        await EndAsync(runner, client);
        throw;
      } finally {
        scope?.Dispose();
      }
    }

    /// <summary>
    /// The Photon <c>UserId</c> of the client with <paramref name="clientId"/>: <see cref="UserIdPrefix"/> and the first
    /// 16 bytes of the SHA-256 of <paramref name="clientId"/> (UTF-8) in lowercase hex. The client id is a secret
    /// between a client and the server, and the slot of a player who dropped goes to whoever starts with it; Realtime's
    /// matchmaking creates rooms that publish every <c>UserId</c> to every client (<c>PublishUserId</c>), so the
    /// <c>UserId</c> must not be the client id. One client id gives one <c>UserId</c>, so a client that comes back with
    /// its client id rejoins as the same Photon user, and the client id cannot be read back from it. A game with its own
    /// matchmaking sets <c>MatchmakingArguments.UserId</c> to this and passes the client id to
    /// <see cref="QuantumRunnerExtensions.InitForMultiplayer"/>. Hiding the client id only helps when it cannot be guessed,
    /// as a new GUID cannot. Thread-safe.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="clientId"/> is null.</exception>
    public static string GetUserId(string clientId) {
      if (clientId == null) {
        throw new ArgumentNullException(nameof(clientId));
      }
      var hash = SHA256.HashData(Encoding.UTF8.GetBytes(clientId));
      return UserIdPrefix + Convert.ToHexString(hash, 0, 16).ToLowerInvariant();
    }

    /// <summary>
    /// Step 1 of <see cref="ConnectAndStartAsync"/>: <see cref="PluginName"/>, <c>MaxPlayers = Input.MAX_COUNT</c>, the
    /// room name, <see cref="GetUserId"/> of the client id as <c>UserId</c>, the room settings of
    /// <paramref name="serverSettings"/> and <paramref name="asyncConfig"/>.
    /// </summary>
    internal static MatchmakingArguments CreateMatchmakingArguments(QuantumServerSettings serverSettings, string roomName, string clientId,
      AsyncConfig asyncConfig) {
      return new MatchmakingArguments {
        PhotonSettings = serverSettings.CreateAppSettings(),
        PluginName = PluginName,
        MaxPlayers = Input.MAX_COUNT,
        RoomName = roomName,
        UserId = GetUserId(clientId),
        PlayerTtlInSeconds = serverSettings.PlayerTtlInSeconds,
        EmptyRoomTtlInSeconds = serverSettings.EmptyRoomTtlInSeconds,
        EnableCrc = serverSettings.EnableCrc,
        AsyncConfig = asyncConfig,
      };
    }

    static void CheckPlayers(IReadOnlyList<RuntimePlayer> players) {
      if (players == null) {
        throw new ArgumentNullException(nameof(players));
      }
      if (players.Count > Input.MAX_COUNT) {
        throw new ArgumentException($"{players.Count} local players are more than Input.MAX_COUNT ({Input.MAX_COUNT}).", nameof(players));
      }
      for (var slot = 0; slot < players.Count; ++slot) {
        if (players[slot] == null) {
          throw new ArgumentException($"The player of slot {slot} is null.", nameof(players));
        }
      }
    }

    /// <summary>
    /// The failure path: shuts down <paramref name="runner"/> when it has started, then disconnects
    /// <paramref name="client"/> and waits until it is disconnected, whatever cancelled the start.
    /// </summary>
    static async System.Threading.Tasks.Task EndAsync(QuantumRunner runner, RealtimeClient client) {
      if (runner != null && runner.State != SessionRunner.SessionState.Shutdown) {
        // Only AddPlayer can fail after the start. This code runs inside Service(); it shuts down from the main thread's
        // next continuation drain, as releases before 3.1.1 stable 2333 needed: they lost a shutdown made there
        // (docs/upstream-reports/quantum-sessionrunner-shutdown-in-start-continuation.md, fixed in 2333).
        await System.Threading.Tasks.Task.Yield();
        await runner.ShutdownAsync(ShutdownCause.Error, "The online start failed after the session started.");
      }
      try {
        await client.DisconnectAsync(CopyOf(AsyncConfig.Global, CancellationToken.None));
      } catch (Exception e) {
        Log.Warn($"QuantumOnline: disconnecting after the failed start failed: {e.Message}");
      }
    }

    /// <summary><paramref name="source"/> with another cancellation token.</summary>
    static AsyncConfig CopyOf(AsyncConfig source, CancellationToken cancellationToken) {
      return new AsyncConfig {
        TaskFactory = source.TaskFactory,
        CreateServiceTask = source.CreateServiceTask,
        ServiceIntervalMs = source.ServiceIntervalMs,
        OperationTimeoutSec = source.OperationTimeoutSec,
        CancellationToken = cancellationToken,
      };
    }
  }
}
