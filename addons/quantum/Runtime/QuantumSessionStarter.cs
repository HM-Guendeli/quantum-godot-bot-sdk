namespace Quantum {
  using System;
  using System.Linq;
  using System.Threading;
  using Godot;
  using Photon.Deterministic;
  using GDictionary = Godot.Collections.Dictionary;

  /// <summary>
  /// Starts a session when its scene runs, the Godot counterpart of Unity's <c>QuantumRunnerLocalDebug</c>, locally or,
  /// with <c>--quantum-online</c> on the command line, online (<see cref="QuantumCommandLine"/>). It stores the
  /// <see cref="RuntimeConfig"/> and the local <see cref="Players"/> as asset codec properties (<c>RuntimeConfig/...</c>,
  /// <c>Players/count</c>, <c>Players/&lt;i&gt;/...</c>; <see cref="AssetPropertyCodec"/>), so the scene file holds one line
  /// per value and the inspector edits them. A value the codec does not accept (a renamed field, a value out of range) is
  /// kept verbatim and written back, so a scene never loses data; the values survive an editor assembly reload
  /// (<see cref="ISerializationListener"/>). The <see cref="SessionConfig"/> is a <see cref="QuantumSessionConfig"/>
  /// resource, embedded in the scene or a shared <c>.tres</c>.
  /// <para>
  /// Outside the editor <see cref="_Ready"/> copies the runtime config, sets its map to the level's <see cref="Map"/>
  /// node when one is set, and uses a copy of the session config with the values Unity derives
  /// (<see cref="QuantumSessionConfigs.WithDerivedValues"/>). Locally it calls <c>InitForLocal</c> (assets from
  /// <see cref="QuantumAssetDB.Global"/>), awaits <see cref="QuantumRunner.StartGameAsync"/> and adds each local player
  /// to its slot; online it calls <see cref="QuantumOnline.ConnectAndStartAsync"/> with <see cref="ServerSettings"/>,
  /// the command line's room and client id and the local players. When a runner already runs
  /// (<see cref="QuantumRunner.Default"/>; a menu started the session) it logs that once and starts nothing, as Unity's
  /// starter. A failed start, also one of an invalid command line, is logged once and never escapes. Leaving the tree
  /// shuts down the runner it started, or cancels the start while it is pending.
  /// In the editor it starts nothing. A development and template tool: a game's menu calls the same <c>Init*</c>
  /// methods and <see cref="QuantumRunner.StartGameAsync"/>, or <see cref="QuantumOnline.ConnectAndStartAsync"/>.
  /// </para>
  /// Main thread only.
  /// </summary>
  [Tool, GlobalClass]
  public partial class QuantumSessionStarter : Node, ISerializationListener {
    const string RuntimeConfigPrefix = nameof(QuantumSessionStarterValues.RuntimeConfig) + "/";
    const string PlayersPrefix = nameof(QuantumSessionStarterValues.Players) + "/";

    QuantumSessionStarterValues _values = new QuantumSessionStarterValues();

    /// <summary>Cancels the start while it is pending (<c>Arguments.CancellationToken</c>); null once it completed.</summary>
    CancellationTokenSource _startCancellation;

    /// <summary>Properties kept verbatim, by name, in the order they were set. A Godot type, so it survives a reload.</summary>
    GDictionary _kept;

    /// <summary>The codec values across an editor assembly reload.</summary>
    GDictionary _reloadState;

    /// <summary>
    /// The clock of the session (<c>SessionRunner.Arguments.DeltaTimeType</c>). <see cref="SimulationUpdateTime.EngineDeltaTime"/>,
    /// as in Unity: the simulation follows the time scale and does not catch up after a debugger break.
    /// </summary>
    [Export]
    public SimulationUpdateTime DeltaTimeType { get; set; } = SimulationUpdateTime.EngineDeltaTime;

    /// <summary>What the session records from its start (<c>SessionRunner.Arguments.RecordingFlags</c>), for a replay.</summary>
    [Export]
    public RecordingFlags RecordingFlags { get; set; }

    /// <summary>
    /// The level's map node (SR open point 3). When it is set, the session's <c>RuntimeConfig.Map</c> is its
    /// <see cref="QuantumMap.MapGuid"/>; the level must be baked, or the start fails with a message that names it. When
    /// it is not set, the stored <c>RuntimeConfig/Map</c> is used.
    /// </summary>
    [Export]
    public QuantumMap Map { get; set; }

    /// <summary>
    /// The Photon connection of an online start (<c>--quantum-online</c>); unused locally. The template's is
    /// <c>QuantumUser/Resources/QuantumServerSettings.tres</c>, whose empty AppId <c>QUANTUM_APP_ID</c> fills.
    /// </summary>
    [Export]
    public QuantumServerSettings ServerSettings { get; set; }

    /// <summary>
    /// The deterministic session config, as Unity's <c>QuantumRunnerLocalDebug.SessionConfig</c>: embedded in the scene or
    /// a <c>.tres</c> that several levels share. When it is not set the session uses Quantum's defaults
    /// (<c>new DeterministicSessionConfig()</c>). In a local session its <c>PlayerCount</c>, when above 0, is the session's
    /// player count; otherwise, and online, <c>Input.MAX_COUNT</c>, as <c>Init</c> sets. Each start uses a copy with the
    /// values Unity derives (<see cref="QuantumSessionConfigs.WithDerivedValues"/>).
    /// </summary>
    [Export]
    public QuantumSessionConfig SessionConfig { get; set; }

    /// <summary>
    /// The arguments the start reads (<see cref="QuantumCommandLine.Parse"/>); <see langword="null"/> for the process's,
    /// <see cref="QuantumCommandLine.Current"/>. For tests.
    /// </summary>
    internal string[] CommandLineArguments { get; set; }

    /// <summary>The start <see cref="_Ready"/> began; it completes when the session started, or the start failed or was cancelled. For tests.</summary>
    internal System.Threading.Tasks.Task Starting { get; private set; }

    /// <summary>The runtime config; each start uses a copy. Replaced by an editor assembly reload.</summary>
    public RuntimeConfig RuntimeConfig => _values.RuntimeConfig;

    /// <summary>
    /// The local players, added to slots 0, 1, ... once the session started: with <c>--quantum-local-players=n</c> the
    /// first n, otherwise all of them locally and the first one online.
    /// </summary>
    /// <exception cref="ArgumentException">The value is null or holds null.</exception>
    public RuntimePlayer[] Players {
      get => _values.Players;
      set {
        if (value == null || value.Contains(null)) {
          throw new ArgumentException("The local players must not be null.", nameof(value));
        }
        _values.Players = value;
        NotifyPropertyListChanged();
      }
    }

    /// <summary>The runner this starter started, or <see langword="null"/> before the start and when it failed or was cancelled.</summary>
    public QuantumRunner Runner { get; private set; }

    /// <summary>
    /// Starts the session, outside the editor: locally, or online with <c>--quantum-online</c>. Code after the await runs
    /// inside the runner's update with the state already <c>Running</c>, where adding players is safe (DEC-052). An
    /// exception is logged once and stops there: it would otherwise only become a Godot error line (R009 F1) or be lost.
    /// </summary>
    public override void _Ready() {
      if (!Engine.IsEditorHint()) {
        Starting = StartAsync();
      }
    }

    /// <summary>The start of <see cref="_Ready"/>; never throws.</summary>
    async System.Threading.Tasks.Task StartAsync() {
      var starter = $"{nameof(QuantumSessionStarter)} '{Name}'";
      if (QuantumRunner.Default != null) {
        // Someone else, a menu most likely, started the session: as Unity's starter, start no second one.
        Log.Info($"{starter}: a runner already runs; no session is started.");
        return;
      }

      var cancellation = new CancellationTokenSource();
      ShutdownArgs? shutdown = null;
      var session = "the session";
      _startCancellation = cancellation;
      try {
        var commandLine = CommandLineArguments == null ? QuantumCommandLine.Current : QuantumCommandLine.Parse(CommandLineArguments);
        var online = commandLine.Online;
        session = online ? "the online session" : "the local session";
        var players = LocalPlayers(commandLine);
        var arguments = CreateArguments(online);
        arguments.CancellationToken = cancellation.Token;
        arguments.ShutdownCallback = args => shutdown = args;
        QuantumRunner runner;
        if (online) {
          var serverSettings = ServerSettings ?? throw new InvalidOperationException(
            $"--quantum-online needs the starter's {nameof(ServerSettings)}: set it to a {nameof(QuantumServerSettings)} resource, such as the template's QuantumUser/Resources/QuantumServerSettings.tres.");
          var room = commandLine.GetRoomName();
          Log.Info($"{starter}: starting online in {(room == null ? "a random room" : $"room '{room}'")} with {players.Length} local player(s).");
          runner = await QuantumOnline.ConnectAndStartAsync(serverSettings, arguments, players, room, commandLine.ClientId);
        } else {
          runner = await QuantumRunner.StartGameAsync(arguments);
        }
        _startCancellation = null;
        Runner = runner;
        if (!online) {
          for (var slot = 0; slot < players.Length; ++slot) {
            runner.Game.AddPlayer(slot, players[slot]);
          }
        }
      } catch (Exception e) {
        _startCancellation = null;
        // Quantum fails the start from inside the runner's update, before its shutdown is complete: decide once it is.
        await System.Threading.Tasks.Task.Yield();
        if (!cancellation.IsCancellationRequested && !IsReported(shutdown)) {
          Log.Exception($"{starter}: {session} did not start", e);
        }
      } finally {
        cancellation.Dispose();
      }
    }

    /// <summary>Shuts down the runner this starter started, or cancels its start while it is pending.</summary>
    public override void _ExitTree() {
      _startCancellation?.Cancel();
      if (Runner != null && Runner.State != SessionRunner.SessionState.Shutdown) {
        Runner.Shutdown();
      }
    }

    public override Godot.Collections.Array<GDictionary> _GetPropertyList() {
      var properties = new Godot.Collections.Array<GDictionary>();
      AssetPropertyCodec.AppendProperties(_values, "", properties);
      if (_kept != null && _kept.Count > 0) {
        // A kept value replaces the codec's property of the same name, so the scene keeps what it had.
        for (var i = properties.Count - 1; i >= 0; --i) {
          if (_kept.ContainsKey(properties[i]["name"])) {
            properties.RemoveAt(i);
          }
        }
        foreach (var (name, value) in _kept) {
          properties.Add(new GDictionary {
            { "name", name },
            { "type", (int)value.VariantType },
            { "usage", (int)PropertyUsageFlags.Storage },
          });
        }
      }
      return properties;
    }

    public override Variant _Get(StringName property) {
      var name = property.ToString();
      if (!IsValueProperty(name)) {
        return default;
      }
      if (_kept != null && _kept.TryGetValue(name, out var kept)) {
        return kept;
      }
      return AssetPropertyCodec.TryGet(_values, name, out var value) ? value : default;
    }

    public override bool _Set(StringName property, Variant value) {
      var name = property.ToString();
      if (!IsValueProperty(name)) {
        return false;
      }
      SetProperty(name, value);
      return true;
    }

    void ISerializationListener.OnBeforeSerialize() {
      var state = new GDictionary();
      var properties = new Godot.Collections.Array<GDictionary>();
      AssetPropertyCodec.AppendProperties(_values, "", properties);
      foreach (var property in properties) {
        var name = property["name"].AsString();
        // A kept value survives in _kept and stays in place of the field's own value.
        if (_kept?.ContainsKey(name) != true && AssetPropertyCodec.TryGet(_values, name, out var value)) {
          state[name] = value;
        }
      }
      _reloadState = state;
    }

    void ISerializationListener.OnAfterDeserialize() {
      // Godot restored the exported properties and _kept; the values are rebuilt from the saved state.
      var state = _reloadState;
      _reloadState = null;
      _values = new QuantumSessionStarterValues();
      if (state != null) {
        foreach (var (name, value) in state) {
          SetProperty(name.AsString(), value);
        }
      }
      ApplyKept();
      NotifyPropertyListChanged();
    }

    /// <summary>
    /// The session's arguments from the stored values: a copy of the runtime config, as Unity's starter makes, with the
    /// <see cref="Map"/> node's GUID when one is set, a copy of the session config (Quantum's defaults without one) with
    /// the values Unity derives, the delta time type and the recording flags. Locally <c>InitForLocal</c> fills the rest
    /// and a session config <c>PlayerCount</c> above 0 is the player count; online
    /// <see cref="QuantumOnline.ConnectAndStartAsync"/> does.
    /// </summary>
    /// <exception cref="InvalidOperationException">The asset database does not list the map node's GUID as a map.</exception>
    SessionRunner.Arguments CreateArguments(bool online) {
      var serializer = new QuantumStandardJsonSerializer();
      var runtimeConfig = serializer.ConfigFromByteArray<RuntimeConfig>(serializer.ConfigToByteArray(_values.RuntimeConfig));
      var map = Map;
      if (map != null) {
        runtimeConfig.Map = new AssetRef<Quantum.Map>(new AssetGuid(map.MapGuid));
        if (!IsMap(QuantumAssetDB.Global.GetAssetType(runtimeConfig.Map.Id))) {
          throw new InvalidOperationException(UnbakedLevelMessage(map));
        }
      }
      var sessionConfig = QuantumSessionConfigs.WithDerivedValues(SessionConfig?.Config ?? new DeterministicSessionConfig());
      var arguments = new SessionRunner.Arguments { DeltaTimeType = DeltaTimeType, RecordingFlags = RecordingFlags };
      if (online) {
        arguments.RuntimeConfig = runtimeConfig;
        arguments.SessionConfig = sessionConfig;
      } else {
        arguments.InitForLocal(runtimeConfig, sessionConfig);
        if (sessionConfig.PlayerCount > 0) {
          arguments.PlayerCount = sessionConfig.PlayerCount;
        }
      }
      return arguments;
    }

    /// <summary>
    /// The local players of this start: the first <c>--quantum-local-players</c> entries of <see cref="Players"/>;
    /// without the argument all of them locally and the first one online.
    /// </summary>
    /// <exception cref="InvalidOperationException">The argument asks for more players than <see cref="Players"/> holds.</exception>
    RuntimePlayer[] LocalPlayers(QuantumCommandLine commandLine) {
      var players = _values.Players;
      var count = commandLine.LocalPlayers ?? (commandLine.Online ? Math.Min(1, players.Length) : players.Length);
      if (count > players.Length) {
        throw new InvalidOperationException(
          $"{QuantumCommandLine.LocalPlayersArgument}={count} asks for {count} local players, but the starter's {nameof(Players)} has {players.Length}.");
      }
      return players[..count];
    }

    static bool IsMap(Type type) {
      return type != null && typeof(Quantum.Map).IsAssignableFrom(type);
    }

    /// <summary>
    /// Why a start fails whose <see cref="Map"/> node's GUID the asset index does not list as a map: its level is not
    /// baked (or was baked into another project).
    /// </summary>
    static string UnbakedLevelMessage(QuantumMap map) {
      var level = map.Owner ?? map;
      var scene = string.IsNullOrEmpty(level.SceneFilePath) ? "a level without a scene file" : $"the level {level.SceneFilePath}";
      using var path = level.GetPathTo(map);
      return $"the QuantumMap '{path}' of {scene} has the map GUID {new AssetGuid(map.MapGuid).ToString(false)}, which the asset index does not list as a Map: "
        + "the level is not baked. Save the level in the editor, which bakes it, or bake it with Project > Tools > Quantum > Bake Current Scene.";
    }

    /// <summary>
    /// Whether the reason of a failed start was already reported: the runner's update threw, which Quantum logged
    /// (<see cref="QuantumRunner.ServiceFailed"/>), or someone shut the runner down while it started. A failure before
    /// or while the runner was created, or after the start, is not.
    /// </summary>
    static bool IsReported(ShutdownArgs? shutdown) {
      return shutdown is { } args && (args.Cause != ShutdownCause.Error || args.Runner is QuantumRunner { ServiceFailed: true });
    }

    /// <summary>Sets a codec property, or keeps the value verbatim when the codec does not accept it.</summary>
    void SetProperty(string name, Variant value) {
      switch (AssetPropertyCodec.TrySet(_values, name, value, out var error)) {
        case AssetPropertyResult.Set:
          _kept?.Remove(name);
          return;
        case AssetPropertyResult.ListChanged:
          _kept?.Remove(name);
          NotifyPropertyListChanged();
          return;
        case AssetPropertyResult.Rejected:
          GD.PushError($"{nameof(QuantumSessionStarter)}: {name}: {error}; the value is kept as it is.");
          break;
        default:
          GD.PushWarning($"{nameof(QuantumSessionStarter)}: {name}: not a stored value; the value is kept as it is.");
          break;
      }
      _kept ??= new GDictionary();
      _kept[name] = value;
    }

    /// <summary>Applies the kept values again after a reload; those the codec now accepts are no longer kept.</summary>
    void ApplyKept() {
      if (_kept == null || _kept.Count == 0) {
        return;
      }
      foreach (var (name, value) in _kept.ToArray()) {
        var result = AssetPropertyCodec.TrySet(_values, name.AsString(), value, out _);
        if (result is AssetPropertyResult.Set or AssetPropertyResult.ListChanged) {
          _kept.Remove(name);
        }
      }
    }

    static bool IsValueProperty(string name) {
      return name.StartsWith(RuntimeConfigPrefix, StringComparison.Ordinal)
        || name.StartsWith(PlayersPrefix, StringComparison.Ordinal);
    }
  }
}
