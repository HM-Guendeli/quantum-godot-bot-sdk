namespace Quantum.BotSDK {
  using Godot;
#if DEBUG
  using System;
  using System.Collections.Generic;
  using System.Linq;
#endif

  /// <summary>
  /// The Bot SDK's autoload, which the editor plugin registers. In a game that Godot's debugger is connected to, it tells
  /// the graph editor about the agents. It does nothing otherwise, and is empty in a release export.
  /// </summary>
  public sealed partial class BotSDKRuntime : Node {
#if DEBUG
    BotDebugRecorder _recorder;

    /// <summary>The games that have simulated a frame, by number.</summary>
    readonly SortedDictionary<int, QuantumGame> _games = new();
    int _nextGame;

    public override void _EnterTree() {
      if (!EngineDebugger.IsActive() || _recorder != null) {
        return;
      }
      _recorder = new BotDebugRecorder();
      QuantumCallback.Subscribe(this, (CallbackSimulateFinished c) => _recorder?.FrameSimulated(NumberOf(c.Game), c.Frame), onlyWhileProcessing: false);
      QuantumCallback.Subscribe(this, (CallbackGameDestroyed c) => Forget(c.Game), onlyWhileProcessing: false);
      EngineDebugger.RegisterMessageCapture(BotDebugMessages.Capture, Callable.From<string, Godot.Collections.Array, bool>(OnMessage));
      EngineDebugger.SendMessage(BotDebugMessages.Ready, new Godot.Collections.Array());
    }

    public override void _ExitTree() {
      if (_recorder == null) {
        return;
      }
      EngineDebugger.UnregisterMessageCapture(BotDebugMessages.Capture);
      QuantumCallback.UnsubscribeListener(this);
      _recorder.Dispose();
      _recorder = null;
      _games.Clear();
    }

    int NumberOf(QuantumGame game) {
      foreach (var (number, known) in _games) {
        if (known == game) {
          return number;
        }
      }
      _games.Add(_nextGame, game);
      return _nextGame++;
    }

    void Forget(QuantumGame game) {
      foreach (var number in _games.Where(g => g.Value == game).Select(g => g.Key).ToList()) {
        _games.Remove(number);
        _recorder?.Forget(number);
      }
    }

    /// <summary>Godot calls this between two frames, never while the simulation runs.</summary>
    bool OnMessage(string message, Godot.Collections.Array data) {
      if (message != BotDebugMessages.PullReceived || BotDebugRequest.Read(data) is not { } request) {
        return false;
      }
      _recorder.Select(request.Agent);
      var reply = new BotDebugReply();
      if (request.WantsAgents) {
        ListAgents(reply, request.Filter);
      }
      if (request.Agent is { } agent) {
        reply.Agent = agent;
        if (_games.TryGetValue(agent.Game, out var game) && game.Frames?.Verified is { } frame) {
          reply.Frame = frame.Number;
          reply.State = _recorder.Read(frame);
          reply.View = ViewOf(game, agent.Entity);
        } else {
          reply.State = new BotDebugState();
        }
      }
      EngineDebugger.SendMessage(BotDebugMessages.Reply, reply.Write());
      return true;
    }

    void ListAgents(BotDebugReply reply, string filter) {
      reply.Agents = new List<BotDebugAgent>();
      foreach (var (number, game) in _games) {
        if (game.Frames?.Verified is { } frame) {
          reply.Games.Add(number, $"Game {number + 1}");
          reply.Agents.AddRange(_recorder.ListAgents(number, frame).Where(Matches));
        }
      }
      reply.AgentCount = reply.Agents.Count;
      reply.Agents = reply.Agents.OrderBy(a => a.Key.Game).ThenBy(a => a.Label, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Key.Entity.Index).ThenBy(a => a.Key.Component).ThenBy(a => a.Key.Index)
        .Take(BotDebugMessages.MaxAgents).ToList();

      bool Matches(BotDebugAgent agent) {
        return $"{agent.Label}\n{agent.RootPath.GetFile()}\n{agent.Key.Entity}".Contains(filter, StringComparison.OrdinalIgnoreCase);
      }
    }

    long ViewOf(QuantumGame game, EntityRef entity) {
      foreach (var node in GetTree().GetNodesInGroup(EntityViewManager.Group)) {
        if (node is EntityViewManager manager && manager.Game == game && manager.GetView(entity) is { } view) {
          return (long)view.GetInstanceId();
        }
      }
      return 0;
    }
#endif
  }
}
