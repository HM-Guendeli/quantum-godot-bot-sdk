namespace Quantum {
  using System;
  using System.Collections.Generic;
  using System.Globalization;
  using System.Linq;
  using System.Security.Cryptography;
  using System.Text;
  using Godot;

  /// <summary>
  /// The <c>--quantum-*</c> arguments of the dev online workflow (SR "Dev online workflow"), read by
  /// <see cref="QuantumSessionStarter"/>:
  /// <list type="bullet">
  /// <item><c>--quantum-online</c>: start online instead of locally;</item>
  /// <item><c>--quantum-room=&lt;name&gt;</c>: the room to join or create (default: <see cref="GetRoomName()"/>);</item>
  /// <item><c>--quantum-client-id=&lt;id&gt;</c>: the client id, for reconnect tests (default: a new GUID per process);</item>
  /// <item><c>--quantum-local-players=&lt;n&gt;</c>: the local players of this instance, 1..<c>Input.MAX_COUNT</c>.</item>
  /// </list>
  /// The prefix <c>--quantum-</c> is reserved: an unknown argument, a missing or extra value, an invalid value and an
  /// argument given twice are errors that name the argument, so a typo never starts an instance some other way.
  /// Main thread only.
  /// </summary>
  public sealed class QuantumCommandLine {
    /// <summary>The prefix of every argument this class reads.</summary>
    public const string Prefix = "--quantum-";

    /// <summary>Starts online.</summary>
    public const string OnlineArgument = Prefix + "online";

    /// <summary>The room name.</summary>
    public const string RoomArgument = Prefix + "room";

    /// <summary>The client id.</summary>
    public const string ClientIdArgument = Prefix + "client-id";

    /// <summary>The local player count.</summary>
    public const string LocalPlayersArgument = Prefix + "local-players";

    /// <summary>The longest room name or client id, in characters.</summary>
    public const int MaxIdLength = 64;

    /// <summary>The prefix of the room name <see cref="DebugRoomName"/> derives.</summary>
    public const string DebugRoomPrefix = "quantum-dev-";

    static readonly Lazy<QuantumCommandLine> _current = new Lazy<QuantumCommandLine>(
      () => Parse(OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs()).ToArray()));

    QuantumCommandLine(bool online, string roomName, string clientId, int? localPlayers) {
      Online = online;
      RoomName = roomName;
      ClientId = clientId;
      LocalPlayers = localPlayers;
    }

    /// <summary>
    /// The arguments of this process, from <c>OS.GetCmdlineArgs()</c> and <c>OS.GetCmdlineUserArgs()</c>, so they work
    /// with and without <c>--</c>. Parsed once: <see cref="ClientId"/> is one GUID per process.
    /// </summary>
    /// <exception cref="ArgumentException">An argument is invalid; thrown on every access.</exception>
    public static QuantumCommandLine Current => _current.Value;

    /// <summary>Whether <c>--quantum-online</c> was given.</summary>
    public bool Online { get; }

    /// <summary>The <c>--quantum-room</c> value, or <see langword="null"/>; see <see cref="GetRoomName()"/>.</summary>
    public string RoomName { get; }

    /// <summary>The <c>--quantum-client-id</c> value, or a new GUID made when the arguments were parsed.</summary>
    public string ClientId { get; }

    /// <summary>The <c>--quantum-local-players</c> value, or <see langword="null"/>.</summary>
    public int? LocalPlayers { get; }

    /// <summary>Reads the <c>--quantum-*</c> arguments of <paramref name="arguments"/>; every other argument is ignored.</summary>
    /// <exception cref="ArgumentException">A <c>--quantum-*</c> argument is invalid; the message names it.</exception>
    public static QuantumCommandLine Parse(IReadOnlyList<string> arguments) {
      if (arguments == null) {
        throw new ArgumentNullException(nameof(arguments));
      }
      var online = false;
      string roomName = null;
      string clientId = null;
      int? localPlayers = null;
      var seen = new HashSet<string>(StringComparer.Ordinal);
      foreach (var argument in arguments) {
        if (argument == null || !argument.StartsWith(Prefix, StringComparison.Ordinal)) {
          continue;
        }
        var separator = argument.IndexOf('=');
        var name = separator < 0 ? argument : argument.Substring(0, separator);
        var value = separator < 0 ? null : argument.Substring(separator + 1);
        if (name is not (OnlineArgument or RoomArgument or ClientIdArgument or LocalPlayersArgument)) {
          throw new ArgumentException($"Unknown argument {Quote(name)}: the arguments are {OnlineArgument}, {RoomArgument}=<name>, {ClientIdArgument}=<id> and {LocalPlayersArgument}=<n>.");
        }
        if (!seen.Add(name)) {
          throw new ArgumentException($"{name} is given more than once.");
        }
        if (name == OnlineArgument) {
          if (value != null) {
            throw new ArgumentException($"{OnlineArgument} takes no value.");
          }
          online = true;
          continue;
        }
        if (value == null) {
          throw new ArgumentException($"{name} needs a value: {name}=<value>.");
        }
        switch (name) {
          case RoomArgument:
            roomName = CheckId(name, value);
            break;
          case ClientIdArgument:
            clientId = CheckId(name, value);
            break;
          default:
            localPlayers = ParseLocalPlayers(value);
            break;
        }
      }
      return new QuantumCommandLine(online, roomName, clientId ?? Guid.NewGuid().ToString(), localPlayers);
    }

    /// <summary>
    /// The room to join or create: <see cref="RoomName"/>; else, in debug builds, <see cref="DebugRoomName"/> of
    /// <c>OS.GetUniqueId()</c> and the project name, so one developer's instances meet; else <see langword="null"/>,
    /// a random room.
    /// </summary>
    /// <exception cref="InvalidOperationException">A debug build without a room argument has no machine id.</exception>
    public string GetRoomName() {
      return GetRoomName(OS.IsDebugBuild(), OS.GetUniqueId(), ProjectSettings.GetSetting("application/config/name").AsString());
    }

    /// <summary><see cref="GetRoomName()"/> with the build kind, machine id and project name given.</summary>
    public string GetRoomName(bool debugBuild, string machineId, string projectName) {
      if (RoomName != null || !debugBuild) {
        return RoomName;
      }
      if (string.IsNullOrEmpty(machineId)) {
        throw new InvalidOperationException($"This platform has no machine id (OS.GetUniqueId()) to derive the debug room name from: pass {RoomArgument}=<name>.");
      }
      return DebugRoomName(machineId, projectName);
    }

    /// <summary>
    /// The debug room name: <see cref="DebugRoomPrefix"/> and the first 8 bytes of the SHA-256 of
    /// <c>&lt;machine id&gt;\n&lt;project name&gt;</c> (UTF-8) in hex. Stable per machine and project, different
    /// between projects, and the machine id cannot be read back from it.
    /// </summary>
    public static string DebugRoomName(string machineId, string projectName) {
      if (machineId == null) {
        throw new ArgumentNullException(nameof(machineId));
      }
      var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{machineId}\n{projectName}"));
      return DebugRoomPrefix + Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }

    static string CheckId(string name, string value) {
      if (string.IsNullOrWhiteSpace(value)) {
        throw new ArgumentException($"{name} is empty.");
      }
      if (value.Length > MaxIdLength) {
        throw new ArgumentException($"{name} is {value.Length} characters long; the limit is {MaxIdLength}.");
      }
      if (value.Any(char.IsControl)) {
        throw new ArgumentException($"{name} contains a control character.");
      }
      return value;
    }

    static int ParseLocalPlayers(string value) {
      if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count < 1 || count > Input.MAX_COUNT) {
        throw new ArgumentException($"{LocalPlayersArgument}={Quote(value)} is not a number in 1..{Input.MAX_COUNT} (Input.MAX_COUNT).");
      }
      return count;
    }

    /// <summary>An argument for a message: at most <see cref="MaxIdLength"/> characters, control characters escaped.</summary>
    static string Quote(string text) {
      var shown = text.Length > MaxIdLength ? text.Substring(0, MaxIdLength) + "..." : text;
      var builder = new StringBuilder(shown.Length + 2).Append('\'');
      foreach (var c in shown) {
        if (char.IsControl(c)) {
          builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
        } else {
          builder.Append(c);
        }
      }
      return builder.Append('\'').ToString();
    }
  }
}
