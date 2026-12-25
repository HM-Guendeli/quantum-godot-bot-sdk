namespace Quantum {
  using System;
  using Godot;
  using Photon.Client;
  using Photon.Realtime;

  /// <summary>
  /// The Photon connection of a game, Godot's counterpart of Unity's <c>PhotonServerSettings</c>: the Realtime
  /// <see cref="Photon.Realtime.AppSettings"/> values that apply to Quantum and the settings of the rooms the game
  /// creates, with Unity's defaults. <see cref="CreateAppSettings"/> gives Realtime a new <see cref="Photon.Realtime.AppSettings"/>.
  /// <para>
  /// A game's resource holds its AppId. When <see cref="AppId"/> is empty, the <c>QUANTUM_APP_ID</c> environment
  /// variable supplies it (DEC-045): this repository keeps the AppId out of its files that way, and every instance the
  /// editor or a test launches inherits it. Our code never writes the AppId to a log line or a file.
  /// </para>
  /// Examples (as Unity's): a fixed cloud region: <see cref="UseNameServer"/> on, <see cref="FixedRegion"/> <c>"us"</c>,
  /// no <see cref="Server"/>; the best region: <see cref="UseNameServer"/> on, no region, no server; a (local) master
  /// server: <see cref="UseNameServer"/> off, <see cref="Server"/> and <see cref="Port"/> (5055) set.
  /// Unity's best-region cache (<c>BestRegionSummaryKey</c>) is left out (SR open point 7).
  /// <para>
  /// A tool script, so the editor creates it as this class: <see cref="QuantumSessionStarter.ServerSettings"/>, a typed
  /// export of a tool node, receives it in the editor too (a non-tool C# script is a placeholder there).
  /// </para>
  /// </summary>
  [Tool, GlobalClass]
  public partial class QuantumServerSettings : Resource {
    /// <summary>The environment variable that supplies the AppId when <see cref="AppId"/> is empty (DEC-045).</summary>
    public const string AppIdVariable = "QUANTUM_APP_ID";

    /// <summary>The Quantum 3 AppId (<see cref="Photon.Realtime.AppSettings.AppIdQuantum"/>); empty to use <c>QUANTUM_APP_ID</c>.</summary>
    [ExportGroup("Photon App Settings")]
    [Export]
    public string AppId { get; set; } = "";

    /// <summary>Only clients with the same version meet (<see cref="Photon.Realtime.AppSettings.AppVersion"/>).</summary>
    [Export]
    public string AppVersion { get; set; } = "";

    /// <summary>Connect to a name server first (<see cref="Photon.Realtime.AppSettings.UseNameServer"/>); off for a master server address.</summary>
    [Export]
    public bool UseNameServer { get; set; } = true;

    /// <summary>The region to connect to; empty for the best region (<see cref="Photon.Realtime.AppSettings.FixedRegion"/>).</summary>
    [Export]
    public string FixedRegion { get; set; } = "";

    /// <summary>A name server or master server address; empty for Photon's cloud (<see cref="Photon.Realtime.AppSettings.Server"/>).</summary>
    [Export]
    public string Server { get; set; } = "";

    /// <summary>The server's port; 0 for the protocol's default (<see cref="Photon.Realtime.AppSettings.Port"/>).</summary>
    [Export(PropertyHint.Range, "0,65535")]
    public int Port { get; set; }

    /// <summary>A proxy for WebSocket connections (<see cref="Photon.Realtime.AppSettings.ProxyServer"/>).</summary>
    [Export]
    public string ProxyServer { get; set; } = "";

    /// <summary>The transport protocol (<see cref="Photon.Realtime.AppSettings.Protocol"/>).</summary>
    [Export]
    public ConnectionProtocol Protocol { get; set; } = ConnectionProtocol.Udp;

    /// <summary>Try other protocols when the first connect fails (<see cref="Photon.Realtime.AppSettings.EnableProtocolFallback"/>).</summary>
    [Export]
    public bool EnableProtocolFallback { get; set; } = true;

    /// <summary>How the client authenticates (<see cref="Photon.Realtime.AppSettings.AuthMode"/>).</summary>
    [Export]
    public AuthModeOption AuthMode { get; set; } = AuthModeOption.AuthOnceWss;

    /// <summary>Receive lobby statistics (<see cref="Photon.Realtime.AppSettings.EnableLobbyStatistics"/>).</summary>
    [Export]
    public bool EnableLobbyStatistics { get; set; }

    /// <summary>The log level of the connection layer (<see cref="Photon.Realtime.AppSettings.NetworkLogging"/>).</summary>
    [Export]
    public Photon.Client.LogLevel NetworkLogging { get; set; } = Photon.Client.LogLevel.Error;

    /// <summary>The log level of the Realtime client (<see cref="Photon.Realtime.AppSettings.ClientLogging"/>).</summary>
    [Export]
    public Photon.Client.LogLevel ClientLogging { get; set; } = Photon.Client.LogLevel.Warning;

    /// <summary>
    /// How long a player who left stays inactive in a room this client creates, in seconds; 0 disables rejoining,
    /// -1 keeps players for the room's lifetime (<see cref="MatchmakingArguments.PlayerTtlInSeconds"/>).
    /// </summary>
    [ExportGroup("Photon Room Settings")]
    [Export]
    public int PlayerTtlInSeconds { get; set; }

    /// <summary>How long an empty room this client creates stays open, in seconds (<see cref="MatchmakingArguments.EmptyRoomTtlInSeconds"/>).</summary>
    [Export]
    public int EmptyRoomTtlInSeconds { get; set; }

    /// <summary>
    /// Add a CRC to every packet to detect corrupted packets (<see cref="MatchmakingArguments.EnableCrc"/>): a low
    /// processing cost for fewer disconnects caused by corrupted input.
    /// </summary>
    [Export]
    public bool EnableCrc { get; set; }

    /// <summary>Rejoining a room (after the 10 s default timeout) needs <see cref="PlayerTtlInSeconds"/> above 0.</summary>
    public bool CanRejoin => PlayerTtlInSeconds > 0;

    /// <summary>
    /// A new <see cref="Photon.Realtime.AppSettings"/> with this resource's values, on each call, so a caller may change
    /// it. The AppId is <see cref="AppId"/>, or the <c>QUANTUM_APP_ID</c> environment variable when that is empty.
    /// </summary>
    /// <exception cref="InvalidOperationException">Neither holds an AppId, or <see cref="Port"/> is out of range.</exception>
    public Photon.Realtime.AppSettings CreateAppSettings() {
      var appId = string.IsNullOrWhiteSpace(AppId) ? System.Environment.GetEnvironmentVariable(AppIdVariable) : AppId;
      if (string.IsNullOrWhiteSpace(appId)) {
        throw new InvalidOperationException(
          $"No Quantum AppId: set {nameof(QuantumServerSettings)}.{nameof(AppId)} in the server settings resource or the {AppIdVariable} environment variable.");
      }
      if (Port < 0 || Port > ushort.MaxValue) {
        throw new InvalidOperationException($"{nameof(QuantumServerSettings)}.{nameof(Port)} {Port} is not in 0..{ushort.MaxValue}.");
      }

      return new Photon.Realtime.AppSettings {
        AppIdQuantum = appId.Trim(),
        AppVersion = AppVersion,
        UseNameServer = UseNameServer,
        FixedRegion = FixedRegion,
        Server = Server,
        Port = (ushort)Port,
        ProxyServer = ProxyServer,
        Protocol = Protocol,
        EnableProtocolFallback = EnableProtocolFallback,
        AuthMode = AuthMode,
        EnableLobbyStatistics = EnableLobbyStatistics,
        NetworkLogging = NetworkLogging,
        ClientLogging = ClientLogging,
      };
    }
  }
}
