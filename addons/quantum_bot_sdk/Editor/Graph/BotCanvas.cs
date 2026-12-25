#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using Godot;

  /// <summary>The canvas with the nodes and links of the open graph.</summary>
  [Tool]
  public partial class BotCanvas : GraphEdit {
    /// <summary>How far from a line a click still hits it, in pixels.</summary>
    const float ClickDistance = 8;

    enum Command {
      Open,
      Rename,
      Convert,
      MakeDefault,
      Mute,
      Copy,
      Duplicate,
      Delete,
      OpenActions,
      OpenRank,
      OpenCommitment,
      OpenCurves,
      Comment,
      TakeOut,
      EditText,
    }

    readonly PopupMenu _menu = new();
    BotEditor _editor;
    BotSearchPopup _search;
    BotDocument _clipboard;
    float _scale = 1;

    /// <summary>The nodes are being replaced: selecting them again is not the user's doing.</summary>
    bool _isBuilding;

    /// <summary>The item the open menu is about.</summary>
    string _menuItem = "";

    /// <summary>The id of the selected transition, or empty.</summary>
    public string SelectedTransition { get; private set; } = "";

    BotDocument Document => _editor.Document;

    public void Setup(BotEditor editor) {
      _editor = editor;
      _scale = EditorInterface.Singleton.GetEditorScale();
      SizeFlagsHorizontal = SizeFlags.ExpandFill;
      SizeFlagsVertical = SizeFlags.ExpandFill;
      ShowArrangeButton = false;
      MinimapEnabled = false;
      // Considerations are large, and it matters to see which one of them runs.
      ZoomMin = 0.08f;
      SetupTree();
      SetupNotes();
      foreach (var kind in Enum.GetValues<BotSlotKind>().Where(k => k != BotSlotKind.Flow)) {
        // "Right" as in the right end of the line, which is at the input. "Left" would tear lines off outputs.
        AddValidRightDisconnectType((int)kind);
      }
      AddChild(_menu);
      _menu.IdPressed += id => Run((Command)id, _menuItem);
      _search = new BotSearchPopup();
      AddChild(_search);
      ConnectionRequest += OnConnectionRequest;
      DisconnectionRequest += OnDisconnectionRequest;
      ConnectionToEmpty += (node, port, position) => AddLinked(node, port, true, position);
      ConnectionFromEmpty += (node, port, position) => AddLinked(node, port, false, position);
      PopupRequest += position => AddNode(position);
      EndNodeMove += SaveMoves;
      DeleteNodesRequest += nodes => DeleteItems(nodes.Select(n => n.ToString()));
      CopyNodesRequest += CopySelected;
      CutNodesRequest += () => {
        CopySelected();
        DeleteItems(SelectedItems());
      };
      PasteNodesRequest += () => Paste(GetLocalMousePosition());
      DuplicateNodesRequest += () => Duplicate(SelectedItems());
      NodeSelected += node => {
        if (!_isBuilding) {
          ClearTransition();
          _editor.Inspect(node.Name);
        }
      };
    }

    IEnumerable<BotGraphNode> GraphNodes => GetChildren().OfType<BotGraphNode>();

    BotGraphNode FindGraphNode(string id) => GraphNodes.FirstOrDefault(n => n.Name == id);

    /// <summary>The selected nodes, without the entry of the graph and the root of a tree.</summary>
    List<string> SelectedNodes() => GraphNodes.Where(n => n.Selected && !n.IsEntry && Document.FindNode(n.Name) is not RootNode).Select(n => n.Name.ToString()).ToList();

    // ---- drawing ----

    /// <summary>Shows a graph as the document has it now. The selection stays.</summary>
    public void Rebuild(IReadOnlyDictionary<string, string> errors) {
      var elements = GetChildren().OfType<GraphElement>().ToList();
      var selected = elements.Where(n => n.Selected).Select(n => n.Name.ToString()).ToHashSet();
      ClearConnections();
      _treeNodes.Clear();
      foreach (var node in elements) {
        RemoveChild(node);
        node.QueueFree();
      }
      if (Document == null) {
        return;
      }
      if (Document.FindNode(SelectedTransition) == null) {
        SelectedTransition = "";
      }
      _isBuilding = true;
      if (_editor.GraphOwner is { } owner && BotEdits.Entry(owner, _editor.Graph) != null) {
        AddGraphNode(owner, true, errors, selected);
      }
      foreach (var item in Document.Nodes.Where(n => n.Graph == _editor.Graph && n is not TransitionNode)) {
        AddGraphNode(item, false, errors, selected);
      }
      AddNotes(selected);
      _isBuilding = false;
      ConnectAll();
    }

    /// <summary>Shows what the watched agent does.</summary>
    public void ShowLive() {
      foreach (var node in GraphNodes) {
        node.ShowLive(_editor.Live);
      }
    }

    void AddGraphNode(BotNode item, bool isEntry, IReadOnlyDictionary<string, string> errors, HashSet<string> selected) {
      var node = new BotGraphNode();
      // The theme is known only in the tree.
      AddChild(node);
      node.Build(_editor, item, isEntry, errors.GetValueOrDefault(item.Id));
      node.Selected = selected.Contains(item.Id);
      node.GuiInput += input => OnNodeInput(node, input);
      if (node.IsInTree) {
        _treeNodes.Add(node);
      }
    }

    void ConnectAll() {
      var nodes = GraphNodes.ToDictionary(n => n.Name.ToString());
      foreach (var link in Document.Links) {
        Join(nodes, link.From, link.FromSlot, link.To, link.ToSlot);
      }
      foreach (var transition in Document.Nodes.OfType<TransitionNode>()) {
        if (!Join(nodes, transition.From, BotGraphNode.TransitionPrefix + transition.Id, transition.To, BotSlots.In)) {
          Join(nodes, transition.From, BotGraphNode.AllTransitions, transition.To, BotSlots.In);
        }
      }
      ShowTransition(1);
    }

    bool Join(Dictionary<string, BotGraphNode> nodes, string from, string fromSlot, string to, string toSlot) {
      if (!nodes.TryGetValue(from, out var source) || !nodes.TryGetValue(to, out var target)) {
        return false;
      }
      var (output, input) = (source.OutputSlots.IndexOf(fromSlot), target.InputSlots.IndexOf(toSlot));
      return output >= 0 && input >= 0 && ConnectNode(source.Name, output, target.Name, input) == Error.Ok;
    }

    public Color ColorOf(TransitionNode transition) {
      return transition.Muted ? BotStyle.Muted
        : transition.Event.Length > 0 || Document.Links.Any(l => l.To == transition.Id && l.ToSlot == BotSlots.Decision) ? BotStyle.FlowPort : BotStyle.OpenPort;
    }

    /// <summary>Selects nodes, or a transition, and moves the view there.</summary>
    public void Show(string id) {
      if (Document.FindNode(id) is TransitionNode transition) {
        SelectTransition(id);
        id = transition.From;
      } else {
        SelectOnly(new[] { id });
      }
      if (FindGraphNode(id) is { } node) {
        ScrollOffset = (node.PositionOffset + node.Size / 2) * Zoom - Size / 2;
      }
    }

    public void SelectOnly(IReadOnlyCollection<string> ids) {
      foreach (var node in GetChildren().OfType<GraphElement>()) {
        node.Selected = ids.Contains(node.Name.ToString());
      }
    }

    /// <summary>Moves the view to the middle of the graph.</summary>
    public void Center() {
      // Without the frames: they get their sizes last.
      var nodes = GetChildren().OfType<GraphNode>().ToList();
      if (nodes.Count == 0) {
        ScrollOffset = -Size / 2;
        return;
      }
      var area = nodes.Select(n => new Rect2(n.PositionOffset, n.Size)).Aggregate((a, b) => a.Merge(b));
      Zoom = Mathf.Clamp(Mathf.Min(Size.X / (area.Size.X + 80 * _scale), Size.Y / (area.Size.Y + 120 * _scale)), ZoomMin, 1f);
      ScrollOffset = area.GetCenter() * Zoom - Size / 2;
    }

    // ---- transitions ----

    public void SelectTransition(string id) {
      if (SelectedTransition == id) {
        return;
      }
      ShowTransition(0);
      SetSelected(null);
      SelectedTransition = id;
      ShowTransition(1);
      _editor.Inspect(id);
      GrabFocus();
    }

    void ClearTransition() {
      ShowTransition(0);
      SelectedTransition = "";
    }

    void ShowTransition(float activity) {
      if (Document?.FindNode(SelectedTransition) is not TransitionNode transition || FindGraphNode(transition.From) is not { } from || FindGraphNode(transition.To) is not { } to) {
        return;
      }
      var port = System.Math.Max(from.OutputSlots.IndexOf(BotGraphNode.TransitionPrefix + transition.Id), from.OutputSlots.IndexOf(BotGraphNode.AllTransitions));
      if (port >= 0 && to.InputSlots.Contains(BotSlots.In)) {
        SetConnectionActivity(from.Name, port, to.Name, to.InputSlots.IndexOf(BotSlots.In), activity);
      }
    }

    /// <summary>The transition whose line is at a point of the canvas, or null.</summary>
    string TransitionAt(Vector2 position) {
      using var hit = GetClosestConnectionAtPoint(position, ClickDistance * _scale);
      if (hit.Count == 0 || FindGraphNode(hit["from_node"].AsString()) is not { } from) {
        return null;
      }
      var slot = from.OutputSlots[hit["from_port"].AsInt32()];
      if (slot.StartsWith(BotGraphNode.TransitionPrefix)) {
        return slot[BotGraphNode.TransitionPrefix.Length..];
      }
      var to = hit["to_node"].AsString();
      return slot == BotGraphNode.AllTransitions ? Document.Nodes.OfType<TransitionNode>().First(t => t.From == from.Name && t.To == to).Id : null;
    }

    // ---- links ----

    (string Node, string Slot) Port(StringName node, long port, bool isOutput) {
      var found = FindGraphNode(node);
      var slots = isOutput ? found?.OutputSlots : found?.InputSlots;
      return (node, slots != null && port >= 0 && port < slots.Count ? slots[(int)port] : "");
    }

    static bool IsTransition(string slot) => slot == BotGraphNode.AllTransitions || slot.StartsWith(BotGraphNode.TransitionPrefix);

    public override bool _IsNodeHoverValid(StringName fromNode, int fromPort, StringName toNode, int toPort) {
      var (from, fromSlot) = Port(fromNode, fromPort, true);
      var (to, toSlot) = Port(toNode, toPort, false);
      return IsTransition(fromSlot) ? toSlot == BotSlots.In && BotSlotRules.CanEnter(Document.FindNode(to))
        : BotSlotRules.CanConnect(Document, from, fromSlot, to, toSlot);
    }

    void OnConnectionRequest(StringName fromNode, long fromPort, StringName toNode, long toPort) {
      if (!_IsNodeHoverValid(fromNode, (int)fromPort, toNode, (int)toPort)) {
        return;
      }
      var (from, fromSlot) = Port(fromNode, fromPort, true);
      var (to, toSlot) = Port(toNode, toPort, false);
      Link(from, fromSlot, to, toSlot);
    }

    void Link(string from, string fromSlot, string to, string toSlot) {
      if (IsTransition(fromSlot)) {
        LeadTransition(fromSlot, from, to);
      } else {
        _editor.Edit("Connect nodes", d => BotEdits.Connect(d, from, fromSlot, to, toSlot));
      }
    }

    /// <summary>Leads the transition of a port to a node: a new one from the free port, otherwise the one that is there.</summary>
    void LeadTransition(string slot, string from, string to) {
      var id = slot.StartsWith(BotGraphNode.TransitionPrefix) ? slot[BotGraphNode.TransitionPrefix.Length..] : "";
      _editor.Edit(id.Length == 0 ? "Add transition" : "Redirect transition", d => {
        if (id.Length == 0) {
          BotEdits.AddTransition(d, from, to);
        } else {
          ((TransitionNode)d.FindNode(id)).To = to;
        }
      });
    }

    void OnDisconnectionRequest(StringName fromNode, long fromPort, StringName toNode, long toPort) {
      var (from, fromSlot) = Port(fromNode, fromPort, true);
      var (to, toSlot) = Port(toNode, toPort, false);
      if (IsTransition(fromSlot)) {
        return;
      }
      // The line goes at once: Godot goes on dragging from the other end.
      DisconnectNode(fromNode, (int)fromPort, toNode, (int)toPort);
      _editor.Edit("Disconnect nodes", d => BotEdits.Disconnect(d, from, fromSlot, to, toSlot), refresh: false);
      _editor.RefreshAfterDrag();
    }

    // ---- new nodes ----

    Vector2I ToDocument(Vector2 position) => (Vector2I)((position + ScrollOffset) / Zoom / _scale).Round();

    /// <summary>Lets the user pick a node and adds it at a point of the canvas.</summary>
    public void AddNode(Vector2 position) {
      if (Document == null) {
        return;
      }
      var at = ToDocument(position);
      _search.Open(PopupPosition(position), BotNodeChoice.For(Document, _editor.Graph), choice => {
        var node = choice.Create();
        _editor.Edit($"Add {choice.Name}", d => BotEdits.Add(d, node, _editor.Graph, at.X, at.Y));
        SelectOnly(new[] { node.Id });
        _editor.SelectWhenReady(node.Id);
      });
    }

    /// <summary>Lets the user pick a node of the document and shows it.</summary>
    public void FindNode() {
      if (Document != null) {
        var width = 420 * _scale;
        _search.Open(PopupPosition(new Vector2((Size.X - width) / 2, 40 * _scale)), BotFinder.All(Document, _editor.TitleOf), choice => _editor.ShowItem(choice.Create().Id),
          BotFinder.Search, "Name, class, node id or asset GUID", width);
      }
    }

    /// <summary>The same for a link that ends in an empty place: the picked node is linked.</summary>
    void AddLinked(StringName name, long port, bool isOutput, Vector2 position) {
      var (other, slot) = Port(name, port, isOutput);
      if (slot.Length == 0) {
        return;
      }
      var isTransition = IsTransition(slot);
      var ruleSlot = isTransition ? BotSlots.In : slot;
      var at = ToDocument(position);
      var choices = BotNodeChoice.For(Document, _editor.Graph).Where(c => BotSlotRules.FindSlot(Document, c.Create(), other, ruleSlot, isOutput) != null).ToList();
      _search.Open(PopupPosition(position), choices, choice => {
        var node = choice.Create();
        var target = BotSlotRules.FindSlot(Document, node, other, ruleSlot, isOutput);
        _editor.Edit($"Add {choice.Name}", d => {
          BotEdits.Add(d, node, _editor.Graph, at.X, at.Y);
          if (BotSlotRules.KindOf(d.FindNode(other), ruleSlot) != BotSlotKind.Flow) {
            _ = isOutput ? BotEdits.Connect(d, other, slot, node.Id, target) : BotEdits.Connect(d, node.Id, target, other, slot);
          } else if (!isOutput) {
            BotEdits.AddTransition(d, node.Id, other);
          } else if (d.FindNode(slot[(slot.IndexOf('/') + 1)..]) is TransitionNode transition) {
            transition.To = node.Id;
          } else {
            BotEdits.AddTransition(d, other, node.Id);
          }
        });
        _editor.SelectWhenReady(node.Id);
      });
    }

    Vector2I PopupPosition(Vector2 position) => BotStyle.PopupPosition(this, position);

    public override bool _CanDropData(Vector2 atPosition, Variant data) => TryGetDropped(data, out _);

    public override void _DropData(Vector2 atPosition, Variant data) {
      if (!TryGetDropped(data, out var id)) {
        return;
      }
      var at = ToDocument(atPosition);
      var graph = _editor.Graph;
      if (Document.FindVariable(id) is { Scope: BotVariableScope.Event } && Document.FindNode(graph) is TransitionNode) {
        _editor.Edit("Set event", d => ((TransitionNode)d.FindNode(graph)).Event = id);
      } else if (Document.FindVariable(id) is { } variable) {
        _editor.Edit($"Add {variable.Name}", d => BotEdits.Add(d, new VariableNode { Name = variable.Name, Variable = id }, graph, at.X, at.Y));
      } else {
        _editor.Edit("Add portal", d => BotEdits.Add(d, new PortalNode { Name = "Portal", Target = id }, graph, at.X, at.Y));
      }
    }

    /// <summary>A variable, where nodes for values make sense, or a state, for a portal to it.</summary>
    bool TryGetDropped(Variant data, out string id) {
      id = data.VariantType == Variant.Type.Dictionary && data.AsGodotDictionary() is var drag && drag.TryGetValue(BotOutline.DragKey, out var value) ? value.AsString() : "";
      if (Document == null) {
        return false;
      }
      var owner = _editor.GraphOwner;
      if (Document.FindVariable(id) is { } variable) {
        return (Document.Kind == BotDocumentKind.HFSM || variable.Scope != BotVariableScope.Event) && (Document.Kind == BotDocumentKind.BT || owner != null);
      }
      return Document.FindNode(id) is StateNode && owner is not TransitionNode;
    }

    // ---- changes to nodes ----

    void SaveMoves() {
      var graph = _editor.Graph;
      var moves = GraphNodes.Select(n => (Id: n.Name.ToString(), n.IsEntry, At: (Vector2I)(n.PositionOffset / _scale).Round())).ToList();
      var notes = NoteElements.OfType<GraphNode>().Select(n => (Id: n.Name.ToString(), At: (Vector2I)(n.PositionOffset / _scale).Round())).ToList();
      _editor.Edit("Move nodes", d => {
        foreach (var (id, at) in notes) {
          if (BotNotes.Find(d, id) is { } note) {
            (note.X, note.Y) = (at.X, at.Y);
          }
        }
        foreach (var (id, isEntry, at) in moves) {
          if (isEntry) {
            BotEdits.SetEntry(d.FindNode(id), graph, at.X, at.Y);
          } else if (d.FindNode(id) is { } node) {
            (node.X, node.Y) = (at.X, at.Y);
          }
        }
        // The order of a tree depends on the positions.
      }, refresh: Document.Kind == BotDocumentKind.BT && _editor.Graph == BotGraphs.Root);
    }

    void DeleteItems(IEnumerable<string> ids) {
      var gone = ids.Where(id => id != _editor.GraphOwner?.Id && Document.FindNode(id) is not RootNode).ToList();
      if (gone.Count == 0 && SelectedTransition.Length > 0) {
        gone.Add(SelectedTransition);
      }
      if (gone.Count > 0) {
        _editor.Edit("Delete nodes", d => BotEdits.Delete(d, gone));
      }
    }

    void CopySelected() {
      if (SelectedItems() is { Count: > 0 } selected) {
        _clipboard = BotEdits.Copy(Document, selected);
      }
    }

    void Paste(Vector2 position) {
      if (_clipboard == null || Document == null) {
        return;
      }
      if (_clipboard.Kind != Document.Kind || !_clipboard.Nodes.Where(n => n.Graph == BotGraphs.Root).All(n => BotSlotRules.BelongsIn(Document, _editor.Graph, n))) {
        _editor.Toast("The copied nodes do not belong in this graph.");
        return;
      }
      var at = new Rect2(Vector2.Zero, Size).HasPoint(position) ? ToDocument(position) : ToDocument(Size / 2);
      var top = _clipboard.Nodes.Where(n => n.Graph == BotGraphs.Root && n is not TransitionNode).Select(n => (n.X, n.Y))
        .Concat(_clipboard.Notes.Where(n => n.Graph == BotGraphs.Root && !BotNotes.IsFrame(n)).Select(n => (n.X, n.Y))).ToList();
      Insert("Paste nodes", _clipboard, at.X - top.Min(n => n.X), at.Y - top.Min(n => n.Y));
    }

    void Duplicate(List<string> ids) {
      if (ids.Count > 0) {
        Insert("Duplicate nodes", BotEdits.Copy(Document, ids), 30, 30);
      }
    }

    void Insert(string action, BotDocument copy, int dx, int dy) {
      var pasted = new List<string>();
      _editor.Edit(action, d => pasted = BotEdits.Paste(d, copy, _editor.Graph, dx, dy));
      _editor.SelectWhenReady(pasted.ToArray());
    }

    // ---- mouse, keys and menus ----

    void OnNodeInput(BotGraphNode node, InputEvent input) {
      if (input is not InputEventMouseButton { Pressed: true } mouse) {
        return;
      }
      if (mouse.ButtonIndex == MouseButton.Left && mouse.DoubleClick && !node.IsEntry) {
        node.AcceptEvent();
        Run(Command.Open, node.Name);
      } else if (mouse.ButtonIndex == MouseButton.Right) {
        node.AcceptEvent();
        if (!node.Selected) {
          SetSelected(node);
        }
        ShowNodeMenu(node);
      }
    }

    public override void _GuiInput(InputEvent @event) {
      if (Document == null) {
        return;
      }
      if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } mouse) {
        if (GetChildren().OfType<GraphNode>().Any(n => n.GetRect().HasPoint(mouse.Position))) {
          // Nodes hand their clicks on to here. A line behind a node must not take them.
          return;
        }
        var transition = TransitionAt(mouse.Position);
        if (transition == null) {
          ClearTransition();
          return;
        }
        AcceptEvent();
        SelectTransition(transition);
        if (mouse.ButtonIndex == MouseButton.Right) {
          ShowTransitionMenu(transition);
        } else if (mouse.DoubleClick) {
          _editor.Open(transition);
        }
      } else if (@event is InputEventKey { Pressed: true, Echo: false } key) {
        var target = SelectedTransition.Length > 0 ? SelectedTransition : SelectedNodes().FirstOrDefault() ?? NoteElements.FirstOrDefault(e => e.Selected)?.Name;
        switch (key.Keycode) {
          case Key.F2 when target != null:
            AcceptEvent();
            Run(Command.Rename, target);
            break;
          case Key.Enter or Key.KpEnter when target != null:
            AcceptEvent();
            Run(Command.Open, target);
            break;
          case Key.F when key.IsCommandOrControlPressed():
            AcceptEvent();
            FindNode();
            break;
          case Key.C when key.GetModifiersMask() == 0:
            AcceptEvent();
            AddComment(GetLocalMousePosition());
            break;
          case Key.Space:
            AcceptEvent();
            AddNode(GetLocalMousePosition());
            break;
          case Key.Escape when _editor.Graph != BotGraphs.Root:
            AcceptEvent();
            _editor.OpenParent();
            break;
        }
      }
    }

    /// <summary>Whether the compiler leaves a node out when it is muted. In a behaviour tree the link to the parent is muted instead.</summary>
    static bool CanMute(BotNode node) => node is StateNode or TransitionSetNode or TransitionNode or ConsiderationNode or AssetNode { Asset: AIAction or ResponseCurve };

    void ShowNodeMenu(BotGraphNode node) {
      var item = Document.FindNode(node.Name);
      if (node.IsEntry || item is RootNode) {
        return;
      }
      _menu.Clear();
      if (BotTree.HasInnerGraph(item)) {
        _menu.AddItem("Open Decorators and Services", (int)Command.Open);
      } else if (item is SharedTreeNode) {
        _menu.AddItem("Open Document", (int)Command.Open);
      }
      if (item is StateNode state) {
        _menu.AddItem("Open", (int)Command.Open);
        if (!state.IsDefault) {
          _menu.AddItem("Make Default State", (int)Command.MakeDefault);
        }
      }
      if (item is ConsiderationNode) {
        _menu.AddItem("Open Actions", (int)Command.OpenActions);
        _menu.AddItem("Open Rank", (int)Command.OpenRank);
        _menu.AddItem("Open Commitment", (int)Command.OpenCommitment);
        _menu.AddItem("Open Response Curves", (int)Command.OpenCurves);
      }
      if (item is StateNode or TransitionSetNode or AssetNode or SharedTreeNode or ConsiderationNode) {
        _menu.AddItem("Rename...", (int)Command.Rename);
      }
      if (item is AssetNode { Asset: { } asset } && BotTree.Family(asset).Length > 0) {
        _menu.AddItem("Convert to...", (int)Command.Convert);
      }
      if (BotTree.ParentLink(Document, item.Id) is { } parent) {
        _menu.AddItem(parent.Muted ? "Unmute" : "Mute", (int)Command.Mute);
      }
      if (CanMute(item)) {
        _menu.AddItem(item.Muted ? "Unmute" : "Mute", (int)Command.Mute);
      }
      if (_menu.ItemCount > 0) {
        _menu.AddSeparator();
      }
      _menu.AddItem("Add Comment...", (int)Command.Comment);
      if (BotNotes.FrameOf(Document, _editor.Graph, item.Id) != null) {
        _menu.AddItem("Take out of Comment", (int)Command.TakeOut);
      }
      _menu.AddSeparator();
      _menu.AddItem("Copy", (int)Command.Copy);
      _menu.AddItem("Duplicate", (int)Command.Duplicate);
      _menu.AddItem("Delete", (int)Command.Delete);
      OpenMenu(node.Name);
    }

    public void ShowTransitionMenu(string id) {
      SelectTransition(id);
      _menu.Clear();
      _menu.AddItem("Open", (int)Command.Open);
      _menu.AddItem("Rename...", (int)Command.Rename);
      _menu.AddItem(Document.FindNode(id).Muted ? "Unmute" : "Mute", (int)Command.Mute);
      _menu.AddSeparator();
      _menu.AddItem("Delete", (int)Command.Delete);
      OpenMenu(id);
    }

    void OpenMenu(string id) {
      _menuItem = id;
      _menu.ResetSize();
      _menu.Popup(new Rect2I(PopupPosition(GetLocalMousePosition()), Vector2I.Zero));
    }

    void Run(Command command, string id) {
      if (FindNote(id) is { } note) {
        RunForNote(command, note);
        return;
      }
      if (Document?.FindNode(id) is not { } item) {
        return;
      }
      // A command from the menu of a selected node is for all selected ones.
      var all = item is TransitionNode ? new List<string> { id } : SelectedNodes();
      if (!all.Contains(id)) {
        all.Add(id);
      }
      switch (command) {
        case Command.Open when item is StateNode or TransitionNode:
          _editor.Open(id);
          break;
        case Command.Open or Command.OpenCurves when item is ConsiderationNode:
          _editor.Open(id + BotGraphs.Curves);
          break;
        case Command.OpenActions:
          _editor.Open(id + BotGraphs.Actions);
          break;
        case Command.OpenRank:
          _editor.Open(id + BotGraphs.Rank);
          break;
        case Command.OpenCommitment:
          _editor.Open(id + BotGraphs.Commitment);
          break;
        case Command.Open when BotTree.HasInnerGraph(item):
          _editor.Open(id);
          break;
        case Command.Open when item is SharedTreeNode shared:
          _editor.OpenTree(shared.Document);
          break;
        case Command.Open when item is PortalNode portal && Document.FindNode(portal.Target) != null:
          _editor.ShowItem(portal.Target);
          break;
        case Command.Rename when item is not (PortalNode or VariableNode):
          _editor.AskName(item.Name, name => _editor.Edit("Rename", d => d.FindNode(id).Name = name));
          break;
        case Command.Convert when item is AssetNode { Asset: { } asset }:
          var position = GetLocalMousePosition();
          _search.Open(PopupPosition(position), BotNodeChoice.Conversions(asset), choice => {
            _editor.Edit($"Convert to {choice.Name}", d => BotTree.Convert(d, (AssetNode)d.FindNode(id), ((AssetNode)choice.Create()).Asset));
          });
          break;
        case Command.Mute when BotTree.ParentLink(Document, id) is { } parent:
          _editor.Edit(parent.Muted ? "Unmute" : "Mute", d => {
            var muted = !BotTree.ParentLink(d, id).Muted;
            foreach (var link in all.Select(n => BotTree.ParentLink(d, n)).Where(l => l != null)) {
              link.Muted = muted;
            }
          });
          break;
        case Command.MakeDefault:
          _editor.Edit("Make default state", d => BotEdits.MakeDefault(d, (StateNode)d.FindNode(id)));
          break;
        case Command.Mute:
          _editor.Edit(item.Muted ? "Unmute" : "Mute", d => {
            var muted = !d.FindNode(id).Muted;
            foreach (var node in all.Select(d.FindNode).Where(CanMute)) {
              node.Muted = muted;
            }
          });
          break;
        case Command.Comment:
          AddComment(GetLocalMousePosition());
          break;
        case Command.TakeOut:
          _editor.Edit("Take out of comment", d => BotNotes.TakeOut(d, _editor.Graph, all));
          break;
        case Command.Copy:
          CopySelected();
          break;
        case Command.Duplicate:
          Duplicate(all);
          break;
        case Command.Delete:
          DeleteItems(all);
          break;
      }
    }
  }
}
#endif
