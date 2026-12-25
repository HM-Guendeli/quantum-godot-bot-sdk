#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System.Collections.Generic;
  using System.Linq;
  using Godot;

  /// <summary>
  /// The tree beside the canvas: the states with their transitions, and the variables of the document by scope. Variables
  /// and states can be dragged onto the canvas; a selected one is edited in the inspector.
  /// </summary>
  [Tool]
  public partial class BotOutline : Tree {
    /// <summary>The key of an item's id in the drag data.</summary>
    public const string DragKey = "bot_item";

    const string StatesSection = "States";
    const string TreeSection = "Tree";
    const string ConsiderationsSection = "Considerations";

    enum Command {
      Open,
      Show,
      Rename,
      Portal,
      ToConfig,
      ToConstant,
      Delete,
    }

    static readonly (BotVariableScope Scope, string Title, string NewName, string Tooltip)[] Sections = {
      (BotVariableScope.Event, "Events", "NewEvent", "Names the game triggers with HFSMManager.TriggerEvent"),
      (BotVariableScope.Blackboard, "Blackboard", "NewEntry", "Values of each agent that change during the game"),
      (BotVariableScope.Constant, "Constants", "NewConstant", "Values compiled into the nodes that use them"),
      (BotVariableScope.Config, "Config", "NewConfig", "Values that an AIConfig asset can change per agent"),
    };

    readonly PopupMenu _menu = new();
    readonly HashSet<string> _collapsed = new();
    BotEditor _editor;
    string _menuItem = "";
    string _renameWhenReady = "";
    bool _isFilling;

    /// <summary>The items that show what an agent does, with their own text and colour.</summary>
    readonly List<(string Id, TreeItem Item, string Text, Color Color)> _live = new();

    BotDocument Document => _editor.Document;

    public void Setup(BotEditor editor) {
      _editor = editor;
      HideRoot = true;
      AllowRmbSelect = true;
      SizeFlagsVertical = SizeFlags.ExpandFill;
      CustomMinimumSize = new Vector2(210 * EditorInterface.Singleton.GetEditorScale(), 0);
      AddChild(_menu);
      _menu.IdPressed += id => Run((Command)id, _menuItem);
      ItemSelected += () => {
        if (!_isFilling && Id(GetSelected()) is { Length: > 0 } id && Document.FindVariable(id) != null) {
          _editor.Inspect(id);
        }
      };
      ItemActivated += () => Run(Document.FindVariable(Id(GetSelected())) != null ? Command.Rename : Document.Kind != BotDocumentKind.HFSM ? Command.Show : Command.Open, Id(GetSelected()));
      ItemEdited += OnItemEdited;
      ItemMouseSelected += (position, button) => {
        if (button == (long)MouseButton.Right) {
          ShowMenu(position);
        }
      };
      ItemCollapsed += item => {
        if (!_isFilling) {
          _ = item.Collapsed ? _collapsed.Add(Id(item)) : _collapsed.Remove(Id(item));
        }
      };
      ButtonClicked += (item, _, _, _) => AddVariable(Id(item));
    }

    static string Id(TreeItem item) => item?.GetMetadata(0).AsString() ?? "";

    public void Refresh() {
      var selected = Id(GetSelected());
      _isFilling = true;
      _live.Clear();
      Clear();
      if (Document != null) {
        var root = CreateItem();
        var isTree = Document.Kind == BotDocumentKind.BT;
        if (isTree) {
          AddTree(Section(root, TreeSection, TreeSection, "The nodes in the order they run. Double-click one to show it."));
        } else if (Document.Kind == BotDocumentKind.UT) {
          AddConsiderations(Section(root, ConsiderationsSection, ConsiderationsSection, "Double-click one to show it"));
        } else {
          AddStates(Section(root, StatesSection, StatesSection, "Double-click a state or transition to open it"), BotGraphs.Root);
        }
        foreach (var (scope, title, _, tooltip) in Sections.Where(s => Document.Kind == BotDocumentKind.HFSM || s.Scope != BotVariableScope.Event)) {
          var section = Section(root, scope.ToString(), title, tooltip);
          section.AddButton(0, GetThemeIcon("Add", "EditorIcons"), tooltipText: "Add");
          foreach (var variable in Document.Variables.Where(v => v.Scope == scope)) {
            var text = scope == BotVariableScope.Event ? variable.Name : $"{variable.Name}: {variable.Type}";
            Item(section, variable.Id, text).SetCustomColor(0, BotStyle.OfValue(variable.Type.ToString()));
          }
        }
        if (selected.Length > 0) {
          Find(root, selected)?.Select(0);
        }
      }
      _isFilling = false;
      if (_renameWhenReady.Length > 0) {
        var id = _renameWhenReady;
        _renameWhenReady = "";
        RenameNextFrame(id);
      }
    }

    void AddStates(TreeItem parent, string graph) {
      foreach (var state in BotEdits.States(Document, graph)) {
        var item = Item(parent, state.Id, (state.IsDefault ? "▶ " : "") + state.Name);
        Emphasize(item, state);
        foreach (var transition in Document.Nodes.OfType<TransitionNode>().Where(t => t.From == state.Id)) {
          var line = Item(item, transition.Id, $"→ {_editor.NameOf(transition.To)}: {_editor.Describe(transition)}");
          line.SetCustomColor(0, GetThemeColor("font_color", "Editor") with { A = 0.6f });
          Emphasize(line, transition);
        }
        AddStates(item, state.Id);
      }
    }

    void AddConsiderations(TreeItem section) {
      foreach (var top in Document.Nodes.OfType<ConsiderationNode>().Where(n => BotEdits.Source(Document, n.Id, BotSlots.In) == null)) {
        Add(section, top);
      }

      void Add(TreeItem parent, BotNode node) {
        var item = Item(parent, node.Id, node.Name);
        Emphasize(item, node);
        foreach (var link in Document.Links.Where(l => l.From == node.Id && l.FromSlot == BotSlots.Next)) {
          if (Document.FindNode(link.To) is ConsiderationNode nested) {
            Add(item, nested);
          }
        }
      }
    }

    void AddTree(TreeItem section) {
      var added = new HashSet<string>();
      foreach (var root in Document.Nodes.OfType<RootNode>()) {
        AddTreeNode(section, root, added);
      }
      foreach (var top in Document.Nodes.Where(n => BotTree.IsChild(n) && BotTree.ParentLink(Document, n.Id) == null)) {
        var item = AddTreeNode(section, top, added);
        item.SetText(0, $"{item.GetText(0)} (not linked)");
        item.SetCustomColor(0, BotStyle.OpenPort);
      }
    }

    TreeItem AddTreeNode(TreeItem parent, BotNode node, HashSet<string> added) {
      added.Add(node.Id);
      var item = Item(parent, node.Id, $"{(_editor.OrderOf(node.Id) is { } order ? $"{order}  " : "")}{node.Name}");
      Emphasize(item, node);
      if (node is not RootNode && _editor.OrderOf(node.Id) == null) {
        // It never runs: it, or a node above it, is muted or not linked.
        item.SetCustomColor(0, BotStyle.OpenPort);
      }
      foreach (var (slot, sign, color) in new[] { (BotSlots.Decorators, "◆", BotStyle.DecoratorPort), (BotSlots.Services, "↻", BotStyle.ServicePort) }) {
        foreach (var chained in BotEdits.Chain(Document, node.Id, slot)) {
          Item(item, chained.Id, $"{sign} {chained.Name}").SetCustomColor(0, color);
        }
      }
      foreach (var child in BotTree.Children(Document, node.Id).Where(c => !added.Contains(c.Id))) {
        AddTreeNode(item, child, added);
      }
      return item;
    }

    /// <summary>Marks the open graph, and muted items.</summary>
    void Emphasize(TreeItem item, BotNode node) {
      if (node.Id == _editor.GraphOwner?.Id) {
        item.SetCustomBgColor(0, GetThemeColor("accent_color", "Editor") with { A = 0.25f });
      }
      if (node.Muted) {
        item.SetCustomColor(0, BotStyle.OpenPort);
      }
    }

    TreeItem Section(TreeItem root, string id, string title, string tooltip) {
      var item = Item(root, id, title);
      item.SetTooltipText(0, tooltip);
      item.SetCustomBgColor(0, GetThemeColor("dark_color_2", "Editor"));
      return item;
    }

    TreeItem Item(TreeItem parent, string id, string text) {
      var item = CreateItem(parent);
      item.SetText(0, text);
      item.SetMetadata(0, id);
      item.Collapsed = _collapsed.Contains(id);
      return item;
    }

    /// <summary>Colours what the watched agent does, and shows the values of its blackboard.</summary>
    public void ShowLive() {
      if (_live.Count == 0 && GetRoot() is { } root) {
        Collect(root);
      }
      foreach (var (id, item, text, color) in _live) {
        if (item.IsEditable(0)) {
          // Its name is being changed.
          continue;
        }
        var status = _editor.Live?.Of(id)?.Status ?? BotDebugStatus.None;
        var isLast = _editor.Live?.AgeOf(id) == 0;
        var shown = Document.FindVariable(id) is { Scope: BotVariableScope.Blackboard } variable && _editor.Live?.ValueOf(variable.Name) is { } value ? $"{variable.Name} = {value}" : text;
        if (item.GetText(0) != shown) {
          item.SetText(0, shown);
        }
        var wanted = status != BotDebugStatus.None ? BotStyle.Of(status) : isLast ? BotStyle.Active : color;
        if (item.GetCustomColor(0) != wanted) {
          item.SetCustomColor(0, wanted);
        }
      }
    }

    void Collect(TreeItem parent) {
      foreach (var item in parent.GetChildren()) {
        if (Document.FindNode(Id(item)) != null || Document.FindVariable(Id(item)) is { Scope: BotVariableScope.Blackboard }) {
          var color = item.GetCustomColor(0);
          // Without a colour of its own an item says black.
          _live.Add((Id(item), item, item.GetText(0), color == Colors.Black || color.A == 0 ? GetThemeColor("font_color") : color));
        }
        Collect(item);
      }
    }

    static TreeItem Find(TreeItem item, string id) {
      return Id(item) == id ? item : item.GetChildren().Select(c => Find(c, id)).FirstOrDefault(f => f != null);
    }

    void AddVariable(string section) {
      var (scope, _, name, _) = Sections.First(s => s.Scope.ToString() == section);
      _collapsed.Remove(section);
      _editor.Edit($"Add {name}", d => _renameWhenReady = BotEdits.AddVariable(d, scope, name).Id);
      _editor.Inspect(_renameWhenReady);
    }

    // ---- names ----

    void Rename(string id) {
      if (GetRoot() is not { } root || Find(root, id) is not { } item) {
        return;
      }
      item.Select(0);
      item.SetText(0, _editor.NameOf(id));
      item.SetEditable(0, true);
      EditSelected();
    }

    void OnItemEdited() {
      var item = GetEdited();
      var (id, name) = (Id(item), item.GetText(0).Trim());
      item.SetEditable(0, false);
      if (name.Length == 0 || name == _editor.NameOf(id)) {
        _editor.QueueRefresh();
        return;
      }
      _editor.Edit("Rename", d => {
        if (d.FindVariable(id) is { } variable) {
          variable.Name = BotEdits.UniqueName(d.Variables.Where(v => v != variable && v.Scope == variable.Scope).Select(v => v.Name), name);
        } else {
          d.FindNode(id).Name = name;
        }
      });
    }

    // ---- menu and drag ----

    void ShowMenu(Vector2 position) {
      _menuItem = Id(GetSelected());
      _menu.Clear();
      if (Document.FindVariable(_menuItem) is { } variable) {
        _menu.AddItem("Rename", (int)Command.Rename);
        if (variable.Scope == BotVariableScope.Constant) {
          _menu.AddItem("Convert to Config", (int)Command.ToConfig);
        } else if (variable.Scope == BotVariableScope.Config) {
          _menu.AddItem("Convert to Constant", (int)Command.ToConstant);
        }
        _menu.AddItem("Delete", (int)Command.Delete);
      } else if (Document.FindNode(_menuItem) is { } node) {
        if (Document.Kind != BotDocumentKind.HFSM) {
          _menu.AddItem("Show", (int)Command.Show);
        }
        if (node is RootNode) {
          _menu.ResetSize();
          _menu.Popup(new Rect2I(BotStyle.PopupPosition(this, position), Vector2I.Zero));
          return;
        }
        if (node is StateNode or TransitionNode) {
          _menu.AddItem("Open", (int)Command.Open);
        } else if (BotTree.HasInnerGraph(node)) {
          _menu.AddItem("Open Decorators and Services", (int)Command.Open);
        }
        _menu.AddItem("Rename", (int)Command.Rename);
        if (node is StateNode && Document.FindNode(_editor.Graph) is not TransitionNode) {
          _menu.AddItem("Create Portal to This State Here", (int)Command.Portal);
        }
        _menu.AddItem("Delete", (int)Command.Delete);
      } else {
        return;
      }
      _menu.ResetSize();
      _menu.Popup(new Rect2I(BotStyle.PopupPosition(this, position), Vector2I.Zero));
    }

    void Run(Command command, string id) {
      var isVariable = Document?.FindVariable(id) != null;
      if (!isVariable && Document?.FindNode(id) == null) {
        return;
      }
      switch (command) {
        case Command.Open:
          _editor.Open(id);
          break;
        case Command.Show:
          _editor.ShowItem(id);
          break;
        case Command.Rename:
          // The mouse button that asked for it is still down.
          CallDeferred(MethodName.RenameLater, id);
          break;
        case Command.Portal:
          _editor.AddPortal(id);
          break;
        case Command.ToConfig:
          _editor.Edit("Convert to config", d => d.FindVariable(id).Scope = BotVariableScope.Config);
          break;
        case Command.ToConstant:
          _editor.Edit("Convert to constant", d => d.FindVariable(id).Scope = BotVariableScope.Constant);
          break;
        case Command.Delete:
          _editor.Edit("Delete", d => {
            if (isVariable) {
              BotEdits.DeleteVariable(d, id);
            } else {
              BotEdits.Delete(d, new[] { id });
            }
          });
          break;
      }
    }

    void RenameLater(string id) => Rename(id);

    /// <summary>The tree knows where a new item is only after it has been drawn.</summary>
    async void RenameNextFrame(string id) {
      await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
      Rename(id);
    }

    public override Variant _GetDragData(Vector2 atPosition) {
      var id = Id(GetItemAtPosition(atPosition));
      if (Document == null || (Document.FindVariable(id) == null && Document.FindNode(id) is not StateNode)) {
        return default;
      }
      SetDragPreview(new Label { Text = _editor.NameOf(id) });
      return new Godot.Collections.Dictionary { { DragKey, id } };
    }
  }
}
#endif
