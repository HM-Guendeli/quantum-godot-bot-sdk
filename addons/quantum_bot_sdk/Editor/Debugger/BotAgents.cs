#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using Godot;

  /// <summary>
  /// The agents of the running games, below the outline. It is there while a game runs. Picking an agent opens its document,
  /// which then shows what the agent does.
  /// </summary>
  [Tool]
  public partial class BotAgents : VBoxContainer {
    const ulong StateInterval = 100;
    const ulong ListInterval = 500;

    /// <summary>After this time an answer is taken for lost.</summary>
    const ulong Patience = 2000;

    /// <summary>What was asked of a game, and what it said last.</summary>
    sealed class Session {
      public ulong AskedAt;
      public ulong ListedAt;
      public bool IsWaiting;
      public BotDebugReply List;
    }

    readonly record struct Choice(int Session, BotAgentKey Agent);

    readonly Dictionary<int, Session> _sessions = new();

    /// <summary>The agents by the number in the metadata of their items.</summary>
    readonly List<(Choice Choice, BotDebugAgent Agent)> _shown = new();
    readonly HashSet<string> _collapsed = new();
    readonly LineEdit _filter = new() { PlaceholderText = "Filter Agents", ClearButtonEnabled = true };
    readonly Tree _tree = new() { HideRoot = true, SizeFlagsVertical = SizeFlags.ExpandFill };
    readonly Label _state = new() { Text = "", TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
    readonly Button _view = new() { Text = "View", TooltipText = "Select the agent's view node in the Remote scene tree", Disabled = true };
    readonly Button _stop = new() { Text = "Stop", TooltipText = "Stop watching the agent", Disabled = true };

    BotEditor _editor;
    BotDebugger _debugger;
    string _signature;
    bool _isFilling;

    Choice? _selected;
    string _rootPath = "";
    long _viewNode;
    BotDebugState _last;

    /// <summary>The document that the watched agent runs.</summary>
    BotDocumentAsset _agentDocument;

    /// <summary>The documents of shared trees by id, as found since the agent was picked.</summary>
    readonly Dictionary<string, BotDocumentAsset> _documents = new();

    public void Setup(BotEditor editor) {
      _editor = editor;
      Visible = false;
      SizeFlagsVertical = SizeFlags.ExpandFill;
      CustomMinimumSize = new Vector2(210, 150) * EditorInterface.Singleton.GetEditorScale();
      AddChild(new Label { Text = "Running Agents" });
      AddChild(_filter);
      AddChild(_tree);
      var row = new HBoxContainer();
      row.AddChild(_state);
      row.AddChild(_view);
      row.AddChild(_stop);
      AddChild(row);
      _filter.TextChanged += _ => {
        foreach (var session in _sessions.Values) {
          session.ListedAt = 0;
        }
      };
      _tree.ItemSelected += () => {
        if (!_isFilling && _tree.GetSelected()?.GetMetadata(0) is { VariantType: Variant.Type.Int } index) {
          Watch(_shown[index.AsInt32()].Choice, _shown[index.AsInt32()].Agent);
        }
      };
      _tree.ItemCollapsed += item => {
        if (!_isFilling && item.GetMetadata(0) is { VariantType: Variant.Type.String } group) {
          _ = item.Collapsed ? _collapsed.Add(group.AsString()) : _collapsed.Remove(group.AsString());
        }
      };
      _view.Pressed += () => {
        if (_selected is { } selected && _viewNode != 0) {
          _debugger.Inspect(selected.Session, _viewNode);
        }
      };
      _stop.Pressed += Stop;
    }

    public bool IsWatching => _selected != null;

    public void Connect(BotDebugger debugger) => _debugger = debugger;

    // ---- asking ----

    public override void _Process(double delta) {
      if (_debugger == null || !IsInstanceValid(_debugger)) {
        return;
      }
      var running = _debugger.Running();
      if (running.Count == 0 && !Visible) {
        return;
      }
      foreach (var ended in _sessions.Keys.Except(running).ToList()) {
        _sessions.Remove(ended);
        if (_selected?.Session == ended) {
          Stop();
        }
      }
      if (Visible != running.Count > 0) {
        Visible = running.Count > 0;
        _editor.UpdateLayout();
      }
      if (!Visible) {
        Fill();
        return;
      }
      if (!_editor.IsVisibleInTree()) {
        return;
      }
      foreach (var id in running) {
        if (!_sessions.TryGetValue(id, out var session)) {
          _sessions.Add(id, session = new Session());
        }
        Ask(id, session);
      }
    }

    void Ask(int id, Session session) {
      var now = Time.GetTicksMsec();
      var agent = _selected is { } selected && selected.Session == id ? selected.Agent : (BotAgentKey?)null;
      var wantsList = session.ListedAt == 0 || now - session.ListedAt >= ListInterval;
      if ((session.IsWaiting && now - session.AskedAt < Patience) || (!wantsList && (agent == null || now - session.AskedAt < StateInterval))) {
        return;
      }
      if (_debugger.Ask(id, new BotDebugRequest(agent, wantsList, _filter.Text.Trim()))) {
        (session.IsWaiting, session.AskedAt) = (true, now);
        if (wantsList) {
          session.ListedAt = now;
        }
      }
    }

    /// <summary>Takes the answer of a game.</summary>
    public void Receive(int id, BotDebugReply reply) {
      if (!_sessions.TryGetValue(id, out var session)) {
        return;
      }
      session.IsWaiting = false;
      if (reply.Agents != null) {
        session.List = reply;
        Fill();
      }
      if (reply.State == null || _selected is not { } selected || selected.Session != id || selected.Agent != reply.Agent) {
        return;
      }
      if (!reply.State.IsAlive) {
        // What it did last stays on the graph.
        (_state.Text, _viewNode, _view.Disabled) = ("The agent is gone", 0, true);
        return;
      }
      if (reply.State.RootPath != _rootPath) {
        // The game gave the agent another AI.
        Follow(reply.State.RootPath);
      }
      _last = reply.State;
      (_state.Text, _viewNode, _view.Disabled) = ($"Frame {reply.Frame}", reply.View, reply.View == 0);
      _editor.ShowLive();
    }

    // ---- the watched agent ----

    void Watch(Choice choice, BotDebugAgent agent) {
      var isNew = _selected != choice;
      _selected = choice;
      _stop.Disabled = false;
      if (isNew) {
        (_last, _viewNode, _view.Disabled, _state.Text) = (null, 0, true, "...");
      }
      Follow(agent.RootPath);
      _editor.ShowLive();
    }

    void Follow(string rootPath) {
      _rootPath = rootPath;
      _documents.Clear();
      _agentDocument = null;
      if (BotDocumentFiles.DocumentOf(rootPath) is { } path) {
        _agentDocument = _editor.OpenDocument(path);
      } else {
        _editor.Toast($"{rootPath.GetFile()} was not compiled from an AI document of this project.");
      }
    }

    void Stop() {
      (_selected, _last, _agentDocument, _rootPath, _viewNode) = (null, null, null, "", 0);
      (_state.Text, _view.Disabled, _stop.Disabled) = ("", true, true);
      _tree.DeselectAll();
      _editor.ShowLive();
    }

    /// <summary>What the watched agent does in a document, or null when none is watched.</summary>
    public BotLive LiveOf(BotDocument document) {
      return _last == null || _agentDocument == null || document == null ? null : new BotLive(_last, _agentDocument.Document, document, FindDocument);
    }

    BotDocument FindDocument(string id) {
      if (!_documents.TryGetValue(id, out var asset)) {
        _documents.Add(id, asset = BotDocumentFiles.FindAsset(id));
      }
      return asset?.Document;
    }

    // ---- the list ----

    void Fill() {
      var lists = _sessions.Where(s => s.Value.List != null).OrderBy(s => s.Key).ToList();
      var signature = string.Join("\n", lists.SelectMany(s => s.Value.List.Agents.Select(a => $"{s.Key} {a}").Append($"{s.Key} {s.Value.List.AgentCount} {s.Value.List.Games.Count}")));
      if (signature == _signature) {
        return;
      }
      _signature = signature;
      _isFilling = true;
      var scroll = _tree.GetScroll();
      _tree.Clear();
      _shown.Clear();
      var root = _tree.CreateItem();
      var groups = new Dictionary<string, TreeItem>();
      foreach (var (id, session) in lists) {
        var list = session.List;
        foreach (var agent in list.Agents) {
          var path = agent.Label.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
          var (label, ai) = (path.LastOrDefault(), agent.RootPath.GetFile());
          path = path.SkipLast(1).ToList();
          if (list.Games.Count > 1) {
            path.Insert(0, list.Games.GetValueOrDefault(agent.Key.Game, "Game"));
          }
          if (lists.Count > 1) {
            path.Insert(0, $"Instance {id + 1}");
          }
          var item = _tree.CreateItem(Group(path));
          item.SetText(0, label != null ? $"{label}  {ai}" : $"{ai}  {agent.Key.Entity}");
          item.SetTooltipText(0, $"{agent.Key.Entity}\n{agent.RootPath}");
          item.SetMetadata(0, _shown.Count);
          var choice = new Choice(id, agent.Key);
          _shown.Add((choice, agent));
          if (choice == _selected) {
            item.Select(0);
          }
        }
        if (list.AgentCount > list.Agents.Count) {
          Note($"{list.AgentCount - list.Agents.Count} more: use the filter");
        }
      }
      if (_shown.Count == 0) {
        Note(_filter.Text.Trim().Length > 0 ? "No agent matches" : "No agents yet");
      }
      _isFilling = false;
      // The size of the tree is known in the next frame.
      _tree.GetChildren(true).OfType<VScrollBar>().FirstOrDefault()?.SetDeferred(Godot.Range.PropertyName.Value, scroll.Y);

      TreeItem Group(List<string> path) {
        var (parent, key) = (root, "");
        foreach (var name in path) {
          key += "/" + name;
          if (!groups.TryGetValue(key, out var group)) {
            groups.Add(key, group = _tree.CreateItem(parent));
            group.SetText(0, name);
            group.SetMetadata(0, key);
            group.SetSelectable(0, false);
            group.Collapsed = _collapsed.Contains(key);
          }
          parent = group;
        }
        return parent;
      }

      void Note(string text) {
        var item = _tree.CreateItem(root);
        item.SetText(0, text);
        item.SetSelectable(0, false);
        item.SetCustomColor(0, BotStyle.OpenPort);
      }
    }
  }
}
#endif
