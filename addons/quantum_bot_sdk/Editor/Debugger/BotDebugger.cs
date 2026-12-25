#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System.Collections.Generic;
  using System.Linq;
  using Godot;
  using GArray = Godot.Collections.Array;

  /// <summary>The editor's end of the line to the running games (<see cref="BotDebugMessages"/>). A session is one running game process.</summary>
  [Tool]
  public partial class BotDebugger : EditorDebuggerPlugin {
    /// <summary>
    /// Godot's own message for picking a node in the Remote scene tree. The Quantum addon's State Inspector uses it too, and
    /// tests it for each version of Godot.
    /// </summary>
    const string InspectObjects = "scene:inspect_objects";

    // Godot types: an assembly reload keeps them.
    Godot.Collections.Array<int> _ready = new();
    BotAgents _agents;

    /// <summary>Sets who gets the answers. The list is made again after an assembly reload.</summary>
    public void Connect(BotAgents agents) => _agents = agents;

    public override bool _HasCapture(string capture) => capture == BotDebugMessages.Capture;

    public override bool _Capture(string message, GArray data, int sessionId) {
      switch (message) {
        case BotDebugMessages.Ready:
          if (!_ready.Contains(sessionId)) {
            _ready.Add(sessionId);
          }
          return true;
        case BotDebugMessages.Reply:
          if (IsInstanceValid(_agents) && BotDebugReply.Read(data) is { } reply) {
            _agents.Receive(sessionId, reply);
          }
          return true;
        default:
          return false;
      }
    }

    /// <summary>The sessions whose game has the Bot SDK and still runs.</summary>
    public List<int> Running() {
      if (_ready.Count == 0) {
        return new List<int>();
      }
      foreach (var ended in _ready.Where(id => GetSession(id)?.IsActive() != true).ToList()) {
        _ready.Remove(ended);
      }
      return _ready.ToList();
    }

    /// <summary>Asks a game. False when it cannot answer now, because it ended or stands at a breakpoint.</summary>
    public bool Ask(int sessionId, BotDebugRequest request) {
      if (GetSession(sessionId) is not { } session || !session.IsActive() || session.IsBreaked()) {
        return false;
      }
      session.SendMessage(BotDebugMessages.Pull, request.Write());
      return true;
    }

    /// <summary>Selects a node of the game in the Remote scene tree and the inspector.</summary>
    public void Inspect(int sessionId, long node) {
      if (GetSession(sessionId) is { } session && session.IsActive()) {
        session.SendMessage(InspectObjects, new GArray { new GArray { (ulong)node }, true });
      }
    }
  }
}
#endif
