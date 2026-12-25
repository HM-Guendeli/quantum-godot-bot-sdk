#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using Godot;

  /// <summary>
  /// The "Bot SDK" screen: the graph editor for AI documents. It shows one document at a time and keeps the changed
  /// ones until they are saved. Every change goes through <see cref="Edit"/>, which makes it undoable.
  /// </summary>
  [Tool]
  public partial class BotEditor : VBoxContainer {
    const string NoDocument = "(no document)";

    readonly MenuButton _documents = new() { Text = NoDocument, Flat = false, TooltipText = "The AI documents of the project" };
    readonly HBoxContainer _path = new();
    readonly Label _hint = new() { Text = "Open an AI document from the list above or the FileSystem dock.", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, SizeFlagsHorizontal = SizeFlags.ExpandFill };
    readonly HSplitContainer _content = new() { SizeFlagsVertical = SizeFlags.ExpandFill };
    readonly ItemList _messages = new() { Visible = false, CustomMinimumSize = new Vector2(0, 110) };
    readonly ConfirmationDialog _nameDialog = new() { Title = "Rename" };
    readonly LineEdit _nameText = new();
    readonly ConfirmationDialog _textDialog = new() { Title = "Comment" };
    readonly TextEdit _text = new() { WrapMode = TextEdit.LineWrappingMode.Boundary };
    readonly VSplitContainer _side = new();
    readonly BotOutline _outline = new();

    /// <summary>The errors of the last compilation, by node.</summary>
    readonly Dictionary<string, string> _errors = new();
    List<BotCompilerMessage> _shownMessages = new();
    List<string> _paths = new();

    /// <summary>The documents with unsaved changes. The references keep Godot from dropping them.</summary>
    readonly List<BotDocumentAsset> _changed = new();

    /// <summary>When the open file was last read or written, to notice changes from outside.</summary>
    readonly Dictionary<string, ulong> _times = new();

    EditorFileDialog _newDialog;
    BotDocumentKind _newKind;

    /// <summary>The names of the project's behaviour trees by document id, as of the last look.</summary>
    Dictionary<string, string> _trees = new();

    /// <summary>The order of the open tree, as of the last refresh.</summary>
    Dictionary<string, int> _order = new();
    Action<string> _named;
    Action<string> _written;
    BotInspected _inspected;
    string[] _selectWhenReady = Array.Empty<string>();
    int _restores;
    bool _isQuiet;
    bool _isRefreshQueued;
    bool _isRefreshAfterDrag;
    bool _centerWhenReady;

    public BotCanvas Canvas { get; } = new();

    /// <summary>The agents of the running games.</summary>
    public BotAgents Agents { get; } = new();

    /// <summary>What the watched agent does in the open document, or null.</summary>
    public BotLive Live { get; private set; }

    public BotDocumentAsset Asset { get; private set; }

    /// <summary>The graph on the canvas (<see cref="BotGraphs"/>).</summary>
    public string Graph { get; private set; } = BotGraphs.Root;

    public BotDocument Document => Asset?.Document;

    /// <summary>The node whose inner graph is open, or null in the document's own graph.</summary>
    public BotNode GraphOwner => Document?.FindNode(BotEdits.Owner(Graph));

    public override void _Ready() {
      Name = "BotSDK";
      SizeFlagsVertical = SizeFlags.ExpandFill;
      SizeFlagsHorizontal = SizeFlags.ExpandFill;
      var bar = new HBoxContainer();
      bar.AddChild(_documents);
      var create = new MenuButton { Text = "New...", Flat = false, TooltipText = "Create an AI document" };
      create.GetPopup().AddItem("State Machine (HFSM)", (int)BotDocumentKind.HFSM);
      create.GetPopup().AddItem("Behaviour Tree (BT)", (int)BotDocumentKind.BT);
      create.GetPopup().AddItem("Utility Theory (UT)", (int)BotDocumentKind.UT);
      create.GetPopup().IdPressed += id => ShowNewDialog((BotDocumentKind)id);
      bar.AddChild(create);
      bar.AddChild(ToolButton("Save", "Save the changed documents. Godot's Save does it too.", () => SaveAll()));
      bar.AddChild(new VSeparator());
      bar.AddChild(ToolButton("Add Node", "Also: right-click or Space on the canvas", () => Canvas.AddNode(Canvas.Size / 2)));
      bar.AddChild(ToolButton("Comment", "Put a frame with a text around the selected nodes, or a sticky note on the canvas. Also: C on the canvas", () => Canvas.AddComment(Canvas.Size / 2)));
      bar.AddChild(ToolButton("Find", "Find a node of this document. Also: Ctrl/Cmd+F on the canvas", () => Canvas.FindNode()));
      bar.AddChild(ToolButton("Center", "Show the whole graph", () => Canvas.Center()));
      bar.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
      bar.AddChild(ToolButton("Compile", "Save this document and write its Quantum assets", () => {
        if (Asset != null) {
          Compile(new List<string> { Asset.ResourcePath });
        }
      }));
      bar.AddChild(ToolButton("Compile All", "Save and compile all documents of the project", () => Compile(BotDocumentFiles.List())));
      AddChild(bar);
      // In a line of its own that scrolls: a long path must not make the dock wider.
      var path = new ScrollContainer { VerticalScrollMode = ScrollContainer.ScrollMode.Disabled, HorizontalScrollMode = ScrollContainer.ScrollMode.ShowNever };
      path.AddChild(_path);
      AddChild(path);
      AddChild(_content);
      AddChild(_messages);
      _side.AddChild(_outline);
      _side.AddChild(Agents);
      _content.AddChild(_side);
      _content.AddChild(Canvas);
      _content.AddChild(_hint);
      _outline.Setup(this);
      Agents.Setup(this);
      // Deferred: the canvas hears of it before its nodes count as visible.
      Canvas.VisibilityChanged += () => {
        if (Canvas.IsVisibleInTree()) {
          CallDeferred(MethodName.ShowLive);
        }
      };
      Canvas.Setup(this);

      _nameDialog.AddChild(_nameText);
      _nameDialog.RegisterTextEnter(_nameText);
      _nameDialog.Confirmed += () => {
        if (_nameText.Text.Trim() is { Length: > 0 } name) {
          _named?.Invoke(name);
        }
      };
      AddChild(_nameDialog);
      _textDialog.AddChild(_text);
      _textDialog.Confirmed += () => {
        if (_text.Text.Trim() is { Length: > 0 } text) {
          _written?.Invoke(text);
        }
      };
      AddChild(_textDialog);

      _documents.AboutToPopup += FillDocuments;
      _documents.GetPopup().IndexPressed += index => OpenDocument(_paths[(int)index]);
      _messages.ItemSelected += index => {
        if (_shownMessages[(int)index] is { NodeId.Length: > 0 } message && message.DocumentId == Document?.Id) {
          ShowItem(message.NodeId);
        }
      };
      Refresh();
    }

    static Button ToolButton(string text, string tooltip, Action pressed) {
      var button = new Button { Text = text, TooltipText = tooltip };
      button.Pressed += pressed;
      return button;
    }

    // ---- documents ----

    void FillDocuments() {
      var menu = _documents.GetPopup();
      menu.Clear();
      _paths = BotDocumentFiles.List();
      foreach (var path in _paths) {
        menu.AddItem(path["res://".Length..] + (_changed.Any(c => c.ResourcePath == path) ? " (*)" : ""));
      }
    }

    public BotDocumentAsset OpenDocument(string path) {
      if (ResourceLoader.Load(path) is not BotDocumentAsset asset) {
        Toast($"{path} is not an AI document.");
        return null;
      }
      if (asset != Asset) {
        EditorInterface.Singleton.EditResource(asset);
      }
      return asset;
    }

    /// <summary>Shows a document. Null closes the open one.</summary>
    public void SetDocument(BotDocumentAsset asset, string graph = BotGraphs.Root) {
      if (Asset == asset) {
        return;
      }
      if (Asset != null) {
        Asset.Disconnect(Resource.SignalName.Changed, new Callable(this, MethodName.OnChanged));
      }
      Asset = asset;
      _errors.Clear();
      _messages.Visible = false;
      if (asset != null) {
        // Not a C# event: the document outlives this control when Godot loads a new assembly.
        asset.Connect(Resource.SignalName.Changed, new Callable(this, MethodName.OnChanged));
        _restores = asset.Restores;
        _times.TryAdd(asset.ResourcePath, FileAccess.GetModifiedTime(asset.ResourcePath));
      }
      Open(graph);
    }

    void ShowNewDialog(BotDocumentKind kind) {
      _newKind = kind;
      if (_newDialog == null) {
        _newDialog = new EditorFileDialog { Access = FileDialog.AccessEnum.Resources, FileMode = FileDialog.FileModeEnum.SaveFile };
        _newDialog.AddFilter("*.tres", "AI documents");
        _newDialog.FileSelected += path => {
          if (BotDocumentFiles.Create(path, _newKind)) {
            OpenDocument(path);
          }
        };
        AddChild(_newDialog);
      }
      _newDialog.CurrentDir = EditorInterface.Singleton.GetCurrentDirectory();
      _newDialog.Title = $"New {kind} Document";
      _newDialog.CurrentFile = $"New{kind}.tres";
      _newDialog.PopupFileDialog();
    }

    /// <summary>The files with unsaved changes.</summary>
    public string[] UnsavedFiles => _changed.Select(c => c.ResourcePath).ToArray();

    /// <summary>Takes over documents with unsaved changes from the editor before an assembly reload.</summary>
    public void SetChanged(IEnumerable<BotDocumentAsset> documents) => _changed.AddRange(documents.Where(d => !_changed.Contains(d)));

    public IReadOnlyList<BotDocumentAsset> Changed => _changed;

    public bool SaveAll() {
      foreach (var asset in _changed.ToList()) {
        var error = ResourceSaver.Save(asset, asset.ResourcePath);
        if (error != Error.Ok) {
          GD.PushError($"Bot SDK: {asset.ResourcePath} was not saved: {error}.");
          continue;
        }
        _times[asset.ResourcePath] = FileAccess.GetModifiedTime(asset.ResourcePath);
        _changed.Remove(asset);
      }
      UpdateTitle();
      return _changed.Count == 0;
    }

    /// <summary>Reads the open document again when its file was changed outside the editor.</summary>
    void ReloadIfChanged() {
      if (Asset == null || !FileAccess.FileExists(Asset.ResourcePath)) {
        return;
      }
      var time = FileAccess.GetModifiedTime(Asset.ResourcePath);
      if (_times.GetValueOrDefault(Asset.ResourcePath, time) == time) {
        return;
      }
      _times[Asset.ResourcePath] = time;
      if (_changed.Contains(Asset)) {
        Toast($"{Asset.ResourcePath} was changed outside the editor. Saving here overwrites that.");
        return;
      }
      if (ResourceLoader.Load(Asset.ResourcePath, "", ResourceLoader.CacheMode.Ignore) is BotDocumentAsset read) {
        Asset.RestoreState(read.SaveState());
        _changed.Remove(Asset);
        UpdateTitle();
      }
    }

    public override void _Notification(int what) {
      if (what == NotificationApplicationFocusIn) {
        ReloadIfChanged();
      }
    }

    // ---- behaviour trees ----

    /// <summary>The place of a node in the order its tree is walked through, or null when it never runs.</summary>
    public int? OrderOf(string id) => _order.TryGetValue(id, out var order) ? order : null;

    /// <summary>Looks for the behaviour trees of the project. The result has their names by document id.</summary>
    public IReadOnlyDictionary<string, string> FindTrees() {
      _trees = new Dictionary<string, string>();
      foreach (var path in BotDocumentFiles.List()) {
        if (ResourceLoader.Load(path) is BotDocumentAsset { Document: { Kind: BotDocumentKind.BT } document }) {
          _trees.TryAdd(document.Id, path.GetFile().GetBaseName());
        }
      }
      return _trees;
    }

    /// <summary>The name of a behaviour tree document, or null when the project has none with this id.</summary>
    public string TreeName(string document) => (_trees.ContainsKey(document) ? _trees : FindTrees()).GetValueOrDefault(document);

    public void OpenTree(string document) {
      var path = BotDocumentFiles.List().FirstOrDefault(p => ResourceLoader.Load(p) is BotDocumentAsset asset && asset.Document.Id == document);
      if (path == null) {
        Toast("Pick the document of this shared tree first.");
      } else {
        OpenDocument(path);
      }
    }

    // ---- changes ----

    /// <summary>
    /// Changes the open document in one undo step. Without <paramref name="refresh"/> the canvas stays as it is: the caller
    /// shows the change.
    /// </summary>
    public void Edit(string action, Action<BotDocument> change, bool refresh = true) {
      if (Asset == null) {
        return;
      }
      var before = Asset.SaveState();
      change(Document);
      var after = Asset.SaveState();
      if (GD.VarToStr(before) == GD.VarToStr(after)) {
        return;
      }
      var undo = EditorInterface.Singleton.GetEditorUndoRedo();
      // Several letters typed into a field are one step.
      undo.CreateAction($"Bot SDK: {action}", refresh ? UndoRedo.MergeMode.Disable : UndoRedo.MergeMode.Ends, Asset);
      undo.AddDoMethod(Asset, BotDocumentAsset.MethodName.RestoreState, after);
      undo.AddUndoMethod(Asset, BotDocumentAsset.MethodName.RestoreState, before);
      undo.CommitAction(false);
      _isQuiet = !refresh;
      Asset.EmitChanged();
      _isQuiet = false;
    }

    void OnChanged() {
      if (!_changed.Contains(Asset)) {
        _changed.Add(Asset);
      }
      UpdateTitle();
      if (!_isQuiet) {
        QueueRefresh();
      }
    }

    /// <summary>Shows the document again at the end of this frame: the control that made a change may still be busy.</summary>
    public void QueueRefresh() {
      if (!_isRefreshQueued) {
        _isRefreshQueued = true;
        CallDeferred(MethodName.Refresh);
      }
    }

    /// <summary>Refreshes when the mouse button is up. Until then the user drags the loose end of a link.</summary>
    public void RefreshAfterDrag() {
      _isRefreshAfterDrag = true;
      SetProcess(true);
    }

    public override void _Process(double delta) {
      if (_isRefreshAfterDrag && !Input.IsMouseButtonPressed(MouseButton.Left)) {
        _isRefreshAfterDrag = false;
        QueueRefresh();
      }
      SetProcess(_isRefreshAfterDrag);
    }

    void Refresh() {
      _isRefreshQueued = false;
      var canEdit = Document != null;
      UpdateLayout();
      if (canEdit && Graph != BotGraphs.Root && GraphOwner == null) {
        Graph = BotGraphs.Root;
      }
      UpdateTitle();
      UpdatePath(canEdit);
      if (!canEdit) {
        return;
      }
      _order = Document.Kind == BotDocumentKind.BT ? BotTree.Order(Document) : new Dictionary<string, int>();
      _outline.Refresh();
      Canvas.Rebuild(_errors);
      ShowLive();
      if (_selectWhenReady.Length > 0) {
        Canvas.SelectOnly(_selectWhenReady);
        _selectWhenReady = Array.Empty<string>();
      }
      if (_restores != Asset.Restores) {
        _restores = Asset.Restores;
        _inspected?.NotifyPropertyListChanged();
      }
      if (_centerWhenReady) {
        _centerWhenReady = false;
        CenterLater();
      }
    }

    /// <summary>Shows the parts that there is something for.</summary>
    public void UpdateLayout() {
      _hint.Visible = Document == null;
      Canvas.Visible = _outline.Visible = Document != null;
      _side.Visible = _outline.Visible || Agents.Visible;
    }

    /// <summary>Shows what the watched agent does now.</summary>
    public void ShowLive() {
      // A queued refresh does it, when the canvas and the outline are of this document.
      if (_isRefreshQueued || (Live == null && !Agents.IsWatching)) {
        return;
      }
      // Hidden rows have no ports for Godot. Asking a node for one now would leave it without ports when it is shown again.
      if (!Canvas.IsVisibleInTree()) {
        return;
      }
      Live = Agents.LiveOf(Document);
      _outline.ShowLive();
      Canvas.ShowLive();
    }

    /// <summary>The nodes know their sizes only after the containers have run.</summary>
    async void CenterLater() {
      await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
      await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
      if (_showWhenReady.Length > 0) {
        Canvas.Show(_showWhenReady);
        _showWhenReady = "";
      } else {
        Canvas.Center();
      }
    }

    string _showWhenReady = "";

    void UpdateTitle() {
      _documents.Text = Asset == null ? NoDocument : Asset.ResourcePath.GetFile().GetBaseName() + (_changed.Contains(Asset) ? " (*)" : "");
    }

    // ---- where we are ----

    void UpdatePath(bool visible) {
      foreach (var child in _path.GetChildren()) {
        _path.RemoveChild(child);
        child.QueueFree();
      }
      if (!visible) {
        return;
      }
      foreach (var graph in BotEdits.Path(Document, Graph)) {
        if (_path.GetChildCount() > 0) {
          _path.AddChild(new Label { Text = "›" });
        }
        if (Document.FindNode(BotEdits.Owner(graph)) is not ConsiderationNode consideration) {
          Add(graph == BotGraphs.Root ? "Root" : NameOf(graph), graph != Graph, () => Open(graph));
          continue;
        }
        Add(consideration.Name, true, () => ShowItem(consideration.Id));
        _path.AddChild(new Label { Text = "›" });
        foreach (var (name, inner) in new[] { ("Actions", BotGraphs.Actions), ("Rank", BotGraphs.Rank), ("Commitment", BotGraphs.Commitment), ("Curves", BotGraphs.Curves) }) {
          Add(name, graph != consideration.Id + inner, () => Open(consideration.Id + inner));
        }
      }

      void Add(string text, bool isFlat, Action pressed) {
        var button = new Button { Text = text, Flat = isFlat };
        button.Pressed += pressed;
        _path.AddChild(button);
      }
    }

    /// <summary>Opens the graph of the document (an empty id), or the one inside a state or transition.</summary>
    public void Open(string graph) {
      Graph = graph;
      _centerWhenReady = true;
      QueueRefresh();
    }

    public void OpenParent() {
      var child = GraphOwner;
      Open(child?.Graph ?? BotGraphs.Root);
      if (child != null) {
        _selectWhenReady = new[] { child.Id };
      }
    }

    /// <summary>Opens the graph a node is drawn in, and shows it there.</summary>
    public void ShowItem(string id) {
      if (Document?.FindNode(id) is not { } node) {
        return;
      }
      _showWhenReady = id;
      Open(node.Graph);
    }

    /// <summary>Selects nodes that appear with the next refresh.</summary>
    public void SelectWhenReady(params string[] ids) {
      _selectWhenReady = ids;
      if (ids.Length == 1) {
        Inspect(ids[0]);
      }
    }

    /// <summary>Shows a node or variable in the inspector.</summary>
    public void Inspect(string id) {
      if (_inspected?.Id == id && _inspected.Asset == Asset && EditorInterface.Singleton.GetInspector().GetEditedObject() == _inspected) {
        return;
      }
      _inspected = new BotInspected(Asset, id);
      EditorInterface.Singleton.InspectObject(_inspected, "", true);
    }

    public void AddPortal(string state) {
      var at = Canvas.Size / 2;
      Canvas._DropData(at, new Godot.Collections.Dictionary { { BotOutline.DragKey, state } });
    }

    public void AskName(string name, Action<string> named) {
      _named = named;
      _nameText.Text = name;
      _nameDialog.PopupCentered((Vector2I)(new Vector2(300, 80) * EditorInterface.Singleton.GetEditorScale()));
      _nameText.GrabFocus();
      _nameText.SelectAll();
    }

    /// <summary>The same for a text of several lines.</summary>
    public void AskText(string text, Action<string> written) {
      _written = written;
      _text.Text = text;
      _textDialog.PopupCentered((Vector2I)(new Vector2(380, 180) * EditorInterface.Singleton.GetEditorScale()));
      _text.GrabFocus();
      _text.SelectAll();
    }

    public void Toast(string text) => EditorInterface.Singleton.GetEditorToaster().PushToast(text, EditorToaster.Severity.Warning);

    // ---- texts ----

    public string NameOf(string id) {
      return Document.FindVariable(id)?.Name ?? Document.FindNode(id) switch {
        PortalNode portal => $"Portal to {(Document.FindNode(portal.Target)?.Name ?? "nothing")}",
        TransitionNode { Name: BotEdits.DefaultTransitionName or "" } transition => $"→ {NameOf(transition.To)}",
        { } node => node.Name,
        _ => "?",
      };
    }

    /// <summary>The name of a node on its own, as the finder shows it.</summary>
    public string TitleOf(BotNode node) => node is TransitionNode transition ? $"{NameOf(transition.From)} → {NameOf(transition.To)}: {Describe(transition)}" : NameOf(node.Id);

    /// <summary>What a transition shows on its state: its name, or its event and decision when nobody named it.</summary>
    public string Describe(TransitionNode transition) {
      var text = transition.Name;
      if (text is BotEdits.DefaultTransitionName or "") {
        var decision = Document.Links.FirstOrDefault(l => l.To == transition.Id && l.ToSlot == BotSlots.Decision)?.From;
        var parts = new[] { Document.FindVariable(transition.Event)?.Name, Document.FindNode(decision ?? "")?.Name }.Where(p => p != null).ToList();
        text = parts.Count > 0 ? string.Join(" + ", parts) : "always";
      }
      return $"{(transition.Priority != 0 ? $"[{transition.Priority}] " : "")}{text}{(transition.Muted ? " (muted)" : "")}";
    }

    // ---- compiling ----

    void Compile(List<string> paths) {
      if (!SaveAll()) {
        Toast("A document could not be saved. Nothing was compiled.");
        return;
      }
      _errors.Clear();
      _shownMessages.Clear();
      var failed = paths.Count(p => !BotDocumentFiles.Compile(p, _shownMessages));
      BotDocumentFiles.Refresh();
      _messages.Clear();
      foreach (var message in _shownMessages) {
        var index = _messages.AddItem(message.Text, GetThemeIcon(message.IsError ? "StatusError" : "StatusWarning", "EditorIcons"));
        _messages.SetItemTooltip(index, "Click to show the node");
        if (message.IsError && message.DocumentId == Document?.Id && message.NodeId.Length > 0) {
          _errors[message.NodeId] = message.Text;
        }
      }
      _messages.Visible = _shownMessages.Count > 0;
      EditorInterface.Singleton.GetEditorToaster().PushToast(failed == 0 ? $"Compiled {paths.Count} AI document{(paths.Count == 1 ? "" : "s")}."
        : $"{failed} of {paths.Count} AI documents have errors.", failed == 0 ? EditorToaster.Severity.Info : EditorToaster.Severity.Error);
      QueueRefresh();
    }
  }
}
#endif
