#if TOOLS
namespace Quantum.Editor {
  using Godot;

  /// <summary>
  /// The editor end of the state inspector's debugger channel: captures the <see cref="QuantumStateProtocol.Capture"/>
  /// messages of every debugger session (one per running game instance) and hands them to the
  /// <see cref="QuantumStatePanel"/>, and the checksum error frame dumps to the <see cref="QuantumFrameDiffPanel"/>; sends the
  /// panel's pulls and commands to a session and tells it whether a session still runs, and
  /// selects a view node of the game in the editor's Remote scene tree (<see cref="Inspect"/>). Added and removed by <see cref="QuantumEditorPlugin"/>. Editor main thread.
  /// </summary>
  [Tool]
  public partial class QuantumStateDebugger : EditorDebuggerPlugin {
    /// <summary>
    /// Godot's own debugger message that selects remote nodes by instance id, as the Remote scene tree sends it: the
    /// game's <c>SceneDebugger</c> selects them and answers <c>remote_objects_selected</c>, so the editor selects the
    /// node in the Remote tree and inspects it (<c>scene/debugger/scene_debugger.cpp</c>). Internal to Godot: checked for
    /// <see cref="InspectedGodotVersion"/> (it was <c>scene:inspect_object</c> before 4.5).
    /// </summary>
    internal const string InspectObjectsMessage = "scene:inspect_objects";

    /// <summary>The Godot version whose <see cref="InspectObjectsMessage"/> was checked; a test fails on another.</summary>
    internal const string InspectedGodotVersion = "4.7.2";

    // A Godot object field: an assembly reload keeps it.
    QuantumStatePanel _panel;
    QuantumFrameDiffPanel _frameDiffPanel;

    /// <summary>Godot creates editor scripts through this constructor, also after an assembly reload.</summary>
    public QuantumStateDebugger() {
    }

    internal QuantumStateDebugger(QuantumStatePanel panel, QuantumFrameDiffPanel frameDiffPanel) {
      _panel = panel;
      _frameDiffPanel = frameDiffPanel;
    }

    public override bool _HasCapture(string capture) {
      return capture == QuantumStateProtocol.Capture;
    }

    /// <summary>
    /// Hands <see cref="QuantumStateProtocol.ReadyMessage"/> and <see cref="QuantumStateProtocol.FrameMessage"/> to the state
    /// panel and <see cref="QuantumStateProtocol.DumpMessage"/> to the frame diff panel.
    /// </summary>
    public override bool _Capture(string message, Godot.Collections.Array data, int sessionId) {
      var panel = _panel != null && IsInstanceValid(_panel) ? _panel : null;
      var frameDiffPanel = _frameDiffPanel != null && IsInstanceValid(_frameDiffPanel) ? _frameDiffPanel : null;
      switch (message) {
        case QuantumStateProtocol.ReadyMessage when panel != null:
          panel.SessionReady(sessionId);
          return true;
        case QuantumStateProtocol.FrameMessage when panel != null:
          panel.Receive(sessionId, data);
          return true;
        case QuantumStateProtocol.DumpMessage when frameDiffPanel != null:
          frameDiffPanel.Receive(sessionId, data);
          return true;
        default:
          return false;
      }
    }

    /// <summary>Whether debugger session <paramref name="sessionId"/> (one the panel heard from) still runs a game.</summary>
    internal bool IsActive(int sessionId) {
      return GetSession(sessionId)?.IsActive() == true;
    }

    /// <summary>
    /// Sends a pull to the session; false when the session is not running or stopped at a breakpoint, where the game is
    /// halted inside a frame.
    /// </summary>
    internal bool Send(int sessionId, Godot.Collections.Array data) {
      return Send(sessionId, QuantumStateProtocol.PullMessage, data);
    }

    /// <summary>Sends a command to the session; false when the session is not running or stopped at a breakpoint.</summary>
    internal bool SendCommand(int sessionId, Godot.Collections.Array data) {
      return Send(sessionId, QuantumStateProtocol.CommandMessage, data);
    }

    bool Send(int sessionId, string message, Godot.Collections.Array data) {
      var session = GetSession(sessionId);
      if (session == null || !session.IsActive() || session.IsBreaked()) {
        return false;
      }
      session.SendMessage(message, data);
      return true;
    }

    /// <summary>
    /// Selects the node with instance id <paramref name="instanceId"/> of the session's game in the Remote scene tree;
    /// false when the session is not running.
    /// </summary>
    internal bool Inspect(int sessionId, ulong instanceId) {
      var session = GetSession(sessionId);
      if (session == null || !session.IsActive()) {
        return false;
      }
      using var ids = new Godot.Collections.Array { instanceId };
      using var data = InspectObjects(ids);
      session.SendMessage(InspectObjectsMessage, data);
      return true;
    }

    /// <summary>The data of <see cref="InspectObjectsMessage"/>: the instance ids, and true to update the selection.</summary>
    internal static Godot.Collections.Array InspectObjects(Godot.Collections.Array ids) {
      return new Godot.Collections.Array { ids, true };
    }
  }
}
#endif
