#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using System.Text;
  using Godot;

  /// <summary>
  /// The "Quantum State" bottom panel: the Runner, Globals, Systems and Entities of a running game instance, like
  /// Quantum's Unity state inspector (R012). The toolbar picks the instance (one debugger session per running game that
  /// reported <see cref="QuantumStateProtocol.Ready"/>), the runner, the predicted or verified frame, the components the
  /// listed entities have ("With") and lack ("Without"), and the page of 100 entities. A fold arrow on Runner, Globals
  /// or an entity asks the game for its <see cref="FramePrinter"/> dump, shown as items below it. An unfolded entity
  /// with a view gets a button that selects its view node in the Remote scene tree (<see cref="QuantumStateDebugger.Inspect"/>).
  /// Commands are Quantum's own debug commands, sent as a <see cref="QuantumStateCommand"/> (<see cref="SendCommand"/>):
  /// a remove button on each entity row destroys the entity, one on each component of an unfolded entity removes the
  /// component, and a system's checkbox enables or disables it. They work only in a game built with <c>DEBUG</c>
  /// defined; otherwise the buttons and checkboxes are disabled and the frame line says so.
  /// <para>
  /// Pull only: while the panel is visible, a timer sends one <see cref="QuantumStateRequest"/> every 0.1 s to the
  /// selected instance, never while a request is in flight (an answer that does not come within 1 s is given up) and
  /// never while the instance is stopped at a breakpoint; the request is made from the tree's fold state. Hidden, it
  /// sends nothing. Each tick also drops the instances whose session stopped; an instance that reports ready again (a
  /// new run in its session) is shown from scratch. The tree is updated in place (<see cref="QuantumStateDump"/>): rows are reused by position, and a
  /// row that shows another entity than before is folded. Added and removed by <see cref="QuantumEditorPlugin"/>, fed by
  /// <see cref="QuantumStateDebugger"/>. Editor main thread.
  /// </para>
  /// </summary>
  [Tool]
  public partial class QuantumStatePanel : EditorDock {
    /// <summary>The title of the panel's tab.</summary>
    internal const string PanelTitle = "Quantum State";

    /// <summary>Seconds between two pulls.</summary>
    internal const double PullInterval = 0.1;

    /// <summary>Timer ticks after which an unanswered pull is given up.</summary>
    internal const int InFlightTicks = 10;

    /// <summary>The text of the item that holds a folded item's arrow until its dump comes.</summary>
    internal const string PlaceholderText = "…";

    /// <summary>The id of an entity row's button that selects its view node.</summary>
    internal const int ViewButton = 0;

    /// <summary>The tooltip of <see cref="ViewButton"/>.</summary>
    internal const string ViewButtonTooltip = "Select the entity's view node in the Remote scene tree.";

    /// <summary>The editor icon of <see cref="ViewButton"/>.</summary>
    internal const string ViewButtonIcon = "Node";

    /// <summary>The id of the button that destroys an entity or removes a component, in the value column.</summary>
    internal const int CommandButton = 1;

    /// <summary>The editor icon of <see cref="CommandButton"/>.</summary>
    internal const string CommandButtonIcon = "Remove";

    /// <summary>The tooltip of an entity row's <see cref="CommandButton"/>.</summary>
    internal const string DestroyTooltip = "Destroy the entity (Quantum debug command).";

    /// <summary>The tooltip of a component's <see cref="CommandButton"/>.</summary>
    internal const string RemoveTooltip = "Remove the component from the entity (Quantum debug command).";

    /// <summary>The tooltip of a system's checkbox.</summary>
    internal const string ToggleTooltip = "Enable or disable the system (Quantum debug command).";

    /// <summary>The tooltip of every command control while the game has no debug commands.</summary>
    internal const string NoCommandsTooltip = "Quantum's debug commands need a game built with DEBUG defined and a local player (a spectating session drops them).";

    /// <summary>Added to the frame line while the game has no debug commands.</summary>
    internal const string NoCommandsNote = "no commands: needs a DEBUG build and a local player";

    /// <summary>The value of a system that is enabled but does not run because a parent is disabled.</summary>
    internal const string ParentDisabledText = "parent disabled";

    const int PredictedItem = 0;
    const int VerifiedItem = 1;

    // Saved and restored by Godot across an assembly reload, as every field of a Variant type is; the controls and tree
    // items are children, which the reload keeps. The constructor runs again on a reload, so it creates no children.
    QuantumStateDebugger _debugger;
    int[] _sessions = Array.Empty<int>();
    int _session = -1;
    int _runner;
    bool _verified;
    int _pageStart;
    int _matching;
    int[] _with = Array.Empty<int>();
    int[] _without = Array.Empty<int>();
    string[] _componentNames = Array.Empty<string>();
    bool _commands;
    bool _inFlight;
    int _inFlightTicks;
    bool _filling;
    OptionButton _instances;
    OptionButton _runners;
    OptionButton _frame;
    MenuButton _withMenu;
    MenuButton _withoutMenu;
    Button _previous;
    Button _next;
    Label _page;
    Label _summary;
    Tree _tree;
    TreeItem _runnerItem;
    TreeItem _globalsItem;
    TreeItem _systemsItem;
    TreeItem _entitiesItem;
    Timer _timer;

    /// <summary>Not a Variant type; made again after an assembly reload.</summary>
    QuantumStateRequest _request;

    /// <summary>Godot creates editor scripts through this constructor, also after an assembly reload.</summary>
    public QuantumStatePanel() {
      Title = PanelTitle;
      DefaultSlot = DockSlot.Bottom;
      AvailableLayouts = DockLayout.Horizontal | DockLayout.Floating;
    }

    /// <summary>The tree, for the tests.</summary>
    internal Tree Tree => _tree;

    internal TreeItem RunnerItem => _runnerItem;

    internal TreeItem GlobalsItem => _globalsItem;

    internal TreeItem SystemsItem => _systemsItem;

    internal TreeItem EntitiesItem => _entitiesItem;

    /// <summary>The selected instance's debugger session id, -1 when none.</summary>
    internal int Session => _session;

    /// <summary>The line next to the page buttons: the shown frame and the entity counts.</summary>
    internal Label Summary => _summary;

    /// <summary>The page buttons' label.</summary>
    internal Label Page => _page;

    /// <summary>Whether a pull waits for its answer.</summary>
    internal bool InFlight => _inFlight;

    /// <summary>The component filter menus, for the tests.</summary>
    internal PopupMenu WithPopup => _withMenu.GetPopup();

    internal PopupMenu WithoutPopup => _withoutMenu.GetPopup();

    /// <summary>The debugger plugin that sends the pulls, null when detached.</summary>
    internal QuantumStateDebugger Debugger => _debugger;

    /// <summary>The debugger plugin that sends the pulls; null detaches the panel.</summary>
    internal void Attach(QuantumStateDebugger debugger) {
      _debugger = debugger;
    }

    public override void _Ready() {
      var content = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
      AddChild(content);
      var toolbar = new HBoxContainer();
      content.AddChild(toolbar);
      _instances = new OptionButton { TooltipText = "The running game instance (one debugger session each)." };
      _runners = new OptionButton { TooltipText = "The runner of the instance." };
      _frame = new OptionButton { TooltipText = "The frame shown: the predicted one or the last verified one." };
      _frame.AddItem("Predicted", PredictedItem);
      _frame.AddItem("Verified", VerifiedItem);
      _withMenu = new MenuButton { Text = "With", Flat = false, TooltipText = "List only entities that have all checked components." };
      _withoutMenu = new MenuButton { Text = "Without", Flat = false, TooltipText = "List only entities that have none of the checked components." };
      _withMenu.GetPopup().HideOnCheckableItemSelection = false;
      _withoutMenu.GetPopup().HideOnCheckableItemSelection = false;
      _previous = new Button { Text = "<", TooltipText = "The previous page of entities." };
      _page = new Label();
      _next = new Button { Text = ">", TooltipText = "The next page of entities." };
      _summary = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill, HorizontalAlignment = HorizontalAlignment.Right };
      toolbar.AddChild(_instances);
      toolbar.AddChild(_runners);
      toolbar.AddChild(_frame);
      toolbar.AddChild(_withMenu);
      toolbar.AddChild(_withoutMenu);
      toolbar.AddChild(_previous);
      toolbar.AddChild(_page);
      toolbar.AddChild(_next);
      toolbar.AddChild(_summary);

      _tree = new Tree {
        Columns = 2,
        HideRoot = true,
        SelectMode = Tree.SelectModeEnum.Row,
        SizeFlagsVertical = SizeFlags.ExpandFill,
      };
      _tree.SetColumnExpandRatio(QuantumStateDump.NameColumn, 1);
      _tree.SetColumnExpandRatio(QuantumStateDump.ValueColumn, 2);
      _tree.SetColumnClipContent(QuantumStateDump.NameColumn, true);
      _tree.SetColumnClipContent(QuantumStateDump.ValueColumn, true);
      content.AddChild(_tree);
      var root = _tree.CreateItem();
      _runnerItem = TopItem(root, "Runner");
      _globalsItem = TopItem(root, "Globals");
      _systemsItem = TopItem(root, "Systems");
      _entitiesItem = _tree.CreateItem(root);
      _entitiesItem.SetText(QuantumStateDump.NameColumn, "Entities");

      _timer = new Timer { WaitTime = PullInterval };
      AddChild(_timer);

      // Signals of children, freed with them: C# events are fine here (DEC-082 is about connections we remove).
      _timer.Timeout += OnTimer;
      _instances.ItemSelected += OnInstanceSelected;
      _runners.ItemSelected += OnRunnerSelected;
      _frame.ItemSelected += OnFrameSelected;
      _withMenu.GetPopup().IdPressed += OnWithPressed;
      _withoutMenu.GetPopup().IdPressed += OnWithoutPressed;
      _previous.Pressed += OnPrevious;
      _next.Pressed += OnNext;
      _tree.ItemCollapsed += OnItemCollapsed;
      _tree.ButtonClicked += OnButtonClicked;
      _tree.ItemEdited += OnItemEdited;
      UpdateToolbar();
      UpdateTimer();
    }

    public override void _Notification(int what) {
      if (what == NotificationVisibilityChanged) {
        UpdateTimer();
      }
    }

    /// <summary>
    /// The instance of debugger session <paramref name="sessionId"/> answers pulls: selected when none is, shown from
    /// scratch when it is the selected one (a new run in the same session).
    /// </summary>
    internal void SessionReady(int sessionId) {
      if (!_sessions.Contains(sessionId)) {
        _sessions = _sessions.Append(sessionId).Order().ToArray();
      }
      if (_session < 0 || _session == sessionId) {
        Select(sessionId);
      }
      UpdateToolbar();
    }

    /// <summary>Debugger session <paramref name="sessionId"/> stopped: it answers no pulls until it is ready again.</summary>
    internal void SessionEnded(int sessionId) {
      if (!_sessions.Contains(sessionId)) {
        return;
      }
      _sessions = _sessions.Where(id => id != sessionId).ToArray();
      if (_session == sessionId) {
        Select(_sessions.Length > 0 ? _sessions[0] : -1);
      }
      UpdateToolbar();
    }

    /// <summary>
    /// Builds the pull for the selected instance and hands it to <paramref name="send"/> (session id, data), which sends
    /// it and returns whether it did; the pull is then in flight. False, without a call, when the panel is hidden, no
    /// instance is selected or a pull is in flight.
    /// </summary>
    internal bool Pull(Func<int, Godot.Collections.Array, bool> send) {
      if (_tree == null || !IsVisibleInTree() || _session < 0 || _inFlight) {
        return false;
      }
      var request = _request ??= new QuantumStateRequest();
      request.Runner = _runner;
      request.Verified = _verified;
      request.With = ToSet(_with);
      request.Without = ToSet(_without);
      request.PageStart = _pageStart;
      request.PageSize = _entitiesItem.Collapsed ? 0 : QuantumStateProtocol.PageSize;
      request.RunnerUnfolded = !_runnerItem.Collapsed;
      request.GlobalsUnfolded = !_globalsItem.Collapsed;
      request.SystemsUnfolded = !_systemsItem.Collapsed;
      request.ComponentNames = _componentNames.Length == 0;
      request.ClearUnfolded();
      if (!_entitiesItem.Collapsed) {
        for (var row = _entitiesItem.GetFirstChild(); row != null; row = row.GetNext()) {
          if (!row.Collapsed && !request.AddUnfolded(RowEntity(row))) {
            break;
          }
        }
      }
      using var data = request.ToArray();
      if (!send(_session, data)) {
        return false;
      }
      _inFlight = true;
      _inFlightTicks = 0;
      return true;
    }

    /// <summary>The answer of debugger session <paramref name="sessionId"/> to a pull: fills the panel when it is the selected one.</summary>
    internal void Receive(int sessionId, Godot.Collections.Array data) {
      if (sessionId != _session || _tree == null) {
        return;
      }
      _inFlight = false;
      var reply = QuantumStateReply.Read(data);
      if (reply == null) {
        return;
      }
      _filling = true;
      try {
        Fill(reply);
      } finally {
        _filling = false;
      }
    }

    /// <summary>
    /// Hands the selected instance's session and the instance id of <paramref name="row"/>'s view node to
    /// <paramref name="inspect"/>, which selects it in the Remote scene tree and returns whether it sent; false, without
    /// a call, when the row shows no view or no instance is selected.
    /// </summary>
    internal bool InspectView(TreeItem row, Func<int, ulong, bool> inspect) {
      var view = ViewOf(row);
      return view != 0 && _session >= 0 && inspect(_session, view);
    }

    /// <summary>
    /// Hands the selected instance's session and the command of <paramref name="item"/> (<see cref="CommandOf"/>) to
    /// <paramref name="send"/>, which sends it and returns whether it did; false, without a call, when the item has no
    /// command, the game has no debug commands or no instance is selected.
    /// </summary>
    internal bool SendCommand(TreeItem item, Func<int, Godot.Collections.Array, bool> send) {
      if (!_commands || _session < 0 || CommandOf(item) is not { } command) {
        return false;
      }
      using var data = command.ToArray();
      return send(_session, data);
    }

    /// <summary>
    /// The command of <paramref name="item"/>: destroy for an entity row, remove component for a component of an
    /// unfolded entity, toggle for a system; null for any other item.
    /// </summary>
    internal QuantumStateCommand CommandOf(TreeItem item) {
      var parent = item.GetParent();
      if (parent == _entitiesItem) {
        return new QuantumStateCommand { Runner = _runner, Kind = QuantumStateProtocol.DestroyEntity, Entity = RowEntity(item) };
      }
      if (parent?.GetParent() == _entitiesItem && ComponentId(item) > 0) {
        return new QuantumStateCommand { Runner = _runner, Kind = QuantumStateProtocol.RemoveComponent, Entity = RowEntity(parent), Component = ComponentId(item) };
      }
      if (IsSystem(item)) {
        return new QuantumStateCommand { Runner = _runner, Kind = QuantumStateProtocol.ToggleSystem, SystemIndex = item.GetMetadata(QuantumStateDump.NameColumn).AsInt32() };
      }
      return null;
    }

    /// <summary>The instance id of the view node <paramref name="row"/> links to, 0 when it has no link.</summary>
    internal static ulong ViewOf(TreeItem row) {
      return row.GetButtonById(QuantumStateDump.NameColumn, ViewButton) < 0 ? 0 : (ulong)row.GetMetadata(QuantumStateDump.ValueColumn).AsInt64();
    }

    /// <summary>The entity a row shows.</summary>
    internal static EntityRef RowEntity(TreeItem row) {
      var key = row.GetMetadata(QuantumStateDump.NameColumn).AsInt64();
      return new EntityRef { Index = (int)(key >> 32), Version = (int)key };
    }

    void Fill(QuantumStateReply reply) {
      _commands = reply.Commands;
      if (reply.ComponentNames.Length > 0) {
        _componentNames = reply.ComponentNames;
        FillFilterMenu(_withMenu.GetPopup(), _with);
        FillFilterMenu(_withoutMenu.GetPopup(), _without);
      }
      var labels = RunnerLabels(reply.Runners);
      if (!Enumerable.Range(0, _runners.ItemCount).Select(_runners.GetItemText).SequenceEqual(labels)) {
        _runners.Clear();
        foreach (var label in labels) {
          _runners.AddItem(label);
        }
      }
      if (reply.Runner >= 0 && reply.Runner < _runners.ItemCount) {
        _runners.Select(reply.Runner);
      } else if (reply.Runners.Length > 0) {
        _runner = 0; // the shown runner is gone: the next pull shows the first
      }

      _matching = reply.MatchingCount;
      if (_pageStart >= _matching) {
        // The list shrank below the page: the next pull asks for the last page.
        _pageStart = _matching == 0 ? 0 : (_matching - 1) / QuantumStateProtocol.PageSize * QuantumStateProtocol.PageSize;
      }
      _summary.Text = reply.FrameNumber < 0
        ? reply.Runners.Length == 0 ? "No running session" : "No runner"
        : $"Frame {reply.FrameNumber} ({(reply.Verified ? "verified" : "predicted")})" + (reply.Commands ? "" : $", {NoCommandsNote}");
      _entitiesItem.SetText(QuantumStateDump.ValueColumn, reply.FrameNumber < 0 ? "" : $"{reply.MatchingCount} of {reply.EntityCount}");

      FillDump(_runnerItem, reply.FrameNumber < 0 ? "" : reply.RunnerDump);
      FillDump(_globalsItem, reply.FrameNumber < 0 ? "" : reply.GlobalsDump);
      if (_systemsItem.Collapsed || reply.FrameNumber < 0 || reply.SystemNames.Length == 0) {
        SetPlaceholder(_systemsItem);
      } else {
        FillSystems(reply.Systems, reply.SystemNames);
      }
      if (!_entitiesItem.Collapsed) {
        FillRows(reply);
      }
      UpdateToolbar();
    }

    /// <summary>Makes the entity rows show the reply's page, reusing the rows by position.</summary>
    void FillRows(QuantumStateReply reply) {
      var rows = reply.Rows;
      var names = new StringBuilder();
      int position = 0, count = 0;
      while (position + 3 <= rows.Length) {
        var componentCount = rows[position + 2];
        if (componentCount < 0 || componentCount > rows.Length - position - 3) {
          break; // malformed
        }
        var entity = new EntityRef { Index = rows[position], Version = rows[position + 1] };
        var key = ((long)entity.Index << 32) | (uint)entity.Version;
        TreeItem row;
        if (count < _entitiesItem.GetChildCount()) {
          row = _entitiesItem.GetChild(count);
        } else {
          row = _tree.CreateItem(_entitiesItem);
          row.SetMetadata(QuantumStateDump.NameColumn, ~key);
        }
        if (row.GetMetadata(QuantumStateDump.NameColumn).AsInt64() != key) {
          // Another entity than before: folded, its old dump gone.
          row.SetMetadata(QuantumStateDump.NameColumn, key);
          row.SetText(QuantumStateDump.NameColumn, entity.ToString());
          row.Collapsed = true;
          SetPlaceholder(row);
          SetViewLink(row, 0);
        }
        names.Clear();
        for (var i = 0; i < componentCount; ++i) {
          var id = rows[position + 3 + i];
          names.Append(i == 0 ? "" : ", ").Append(id > 0 && id < _componentNames.Length ? _componentNames[id] : $"#{id}");
        }
        row.SetText(QuantumStateDump.ValueColumn, names.ToString());
        SetCommandButton(row, DestroyTooltip);
        if (!row.Collapsed && reply.DumpOf(entity) is { } dump) {
          QuantumStateDump.Fill(_tree, row, dump);
          for (var component = row.GetFirstChild(); component != null; component = component.GetNext()) {
            if (ComponentId(component) > 0) {
              SetCommandButton(component, RemoveTooltip);
            } else {
              component.ClearButtons();
            }
          }
        }
        SetViewLink(row, row.Collapsed ? 0 : reply.ViewOf(entity));
        position += 3 + componentCount;
        ++count;
      }
      QuantumStateDump.Trim(_entitiesItem, count);
    }

    /// <summary>The dump below an unfolded Runner or Globals item; a folded one, or one without dump, keeps the placeholder.</summary>
    void FillDump(TreeItem item, string dump) {
      if (item.Collapsed || dump.Length == 0) {
        SetPlaceholder(item);
      } else {
        QuantumStateDump.Fill(_tree, item, dump);
      }
    }

    /// <summary>
    /// Makes the items under Systems show the reply's systems (runtime index, depth and flags, and names, depth first),
    /// reusing the items by position at each depth; a system's checkbox shows whether it is enabled itself.
    /// </summary>
    void FillSystems(int[] systems, string[] names) {
      var parents = new List<TreeItem> { _systemsItem };
      var used = new List<int> { 0 };
      for (int i = 0, n = 0; i + 2 < systems.Length && n < names.Length; i += 3, ++n) {
        // A depth more than one below its parent (a malformed reply) is put directly below it.
        var depth = Math.Clamp(systems[i + 1], 0, parents.Count - 1);
        while (parents.Count > depth + 1) {
          QuantumStateDump.Trim(parents[^1], used[^1]);
          parents.RemoveAt(parents.Count - 1);
          used.RemoveAt(used.Count - 1);
        }
        var parent = parents[depth];
        var item = used[depth] < parent.GetChildCount() ? parent.GetChild(used[depth]) : _tree.CreateItem(parent);
        ++used[depth];
        var flags = systems[i + 2];
        var enabled = (flags & QuantumStateProtocol.SystemEnabledSelf) != 0;
        item.ClearButtons();
        item.SetText(QuantumStateDump.NameColumn, names[n]);
        item.SetMetadata(QuantumStateDump.NameColumn, systems[i]);
        item.SetCellMode(QuantumStateDump.ValueColumn, TreeItem.TreeCellMode.Check);
        item.SetChecked(QuantumStateDump.ValueColumn, enabled);
        item.SetText(QuantumStateDump.ValueColumn, enabled && (flags & QuantumStateProtocol.SystemEnabledInHierarchy) == 0 ? ParentDisabledText : "");
        item.SetEditable(QuantumStateDump.ValueColumn, _commands);
        item.SetTooltipText(QuantumStateDump.ValueColumn, _commands ? ToggleTooltip : NoCommandsTooltip);
        parents.Add(item);
        used.Add(0);
      }
      for (var level = parents.Count - 1; level >= 0; --level) {
        QuantumStateDump.Trim(parents[level], used[level]);
      }
    }

    /// <summary>Leaves <paramref name="item"/> one placeholder child, which gives it its fold arrow.</summary>
    void SetPlaceholder(TreeItem item) {
      QuantumStateDump.Trim(item, 1);
      var placeholder = item.GetFirstChild() ?? _tree.CreateItem(item);
      QuantumStateDump.Trim(placeholder, 0);
      placeholder.ClearButtons();
      placeholder.SetCellMode(QuantumStateDump.ValueColumn, TreeItem.TreeCellMode.String);
      placeholder.SetEditable(QuantumStateDump.ValueColumn, false);
      placeholder.SetTooltipText(QuantumStateDump.ValueColumn, "");
      placeholder.SetText(QuantumStateDump.NameColumn, PlaceholderText);
      placeholder.SetText(QuantumStateDump.ValueColumn, "");
    }

    /// <summary>Gives <paramref name="item"/> the <see cref="CommandButton"/>, disabled while the game has no debug commands.</summary>
    void SetCommandButton(TreeItem item, string tooltip) {
      var index = item.GetButtonById(QuantumStateDump.ValueColumn, CommandButton);
      var text = _commands ? tooltip : NoCommandsTooltip;
      if (index < 0) {
        var icon = EditorInterface.Singleton.GetEditorTheme().GetIcon(CommandButtonIcon, "EditorIcons");
        item.AddButton(QuantumStateDump.ValueColumn, icon, CommandButton, !_commands, text);
      } else {
        item.SetButtonDisabled(QuantumStateDump.ValueColumn, index, !_commands);
        item.SetButtonTooltipText(QuantumStateDump.ValueColumn, index, text);
      }
    }

    /// <summary>The component id named by <paramref name="item"/>'s name, 0 when no component has that name.</summary>
    int ComponentId(TreeItem item) {
      return _componentNames.Length < 2 ? 0 : Math.Max(0, Array.IndexOf(_componentNames, item.GetText(QuantumStateDump.NameColumn), 1));
    }

    /// <summary>Whether <paramref name="item"/> is a system below Systems.</summary>
    bool IsSystem(TreeItem item) {
      if (item.GetCellMode(QuantumStateDump.ValueColumn) != TreeItem.TreeCellMode.Check) {
        return false;
      }
      for (var parent = item.GetParent(); parent != null; parent = parent.GetParent()) {
        if (parent == _systemsItem) {
          return true;
        }
      }
      return false;
    }

    /// <summary>Gives <paramref name="row"/> the button that selects view node <paramref name="view"/>; 0 removes it.</summary>
    static void SetViewLink(TreeItem row, ulong view) {
      var index = row.GetButtonById(QuantumStateDump.NameColumn, ViewButton);
      if (view == 0) {
        if (index >= 0) {
          row.EraseButton(QuantumStateDump.NameColumn, index);
        }
        return;
      }
      if (index < 0) {
        var icon = EditorInterface.Singleton.GetEditorTheme().GetIcon(ViewButtonIcon, "EditorIcons");
        row.AddButton(QuantumStateDump.NameColumn, icon, ViewButton, false, ViewButtonTooltip);
      }
      row.SetMetadata(QuantumStateDump.ValueColumn, (long)view);
    }

    TreeItem TopItem(TreeItem root, string name) {
      var item = _tree.CreateItem(root);
      item.SetText(QuantumStateDump.NameColumn, name);
      item.Collapsed = true;
      SetPlaceholder(item);
      return item;
    }

    /// <summary>Shows the instance of <paramref name="sessionId"/> (-1: none) from scratch.</summary>
    void Select(int sessionId) {
      _session = sessionId;
      _inFlight = false;
      _runner = 0;
      _pageStart = 0;
      _matching = 0;
      _with = Array.Empty<int>();
      _without = Array.Empty<int>();
      _componentNames = Array.Empty<string>();
      _commands = false;
      if (_tree == null) {
        return;
      }
      _filling = true;
      try {
        _runners.Clear();
        _withMenu.GetPopup().Clear();
        _withoutMenu.GetPopup().Clear();
        _summary.Text = "";
        _entitiesItem.SetText(QuantumStateDump.ValueColumn, "");
        QuantumStateDump.Trim(_entitiesItem, 0);
        SetPlaceholder(_runnerItem);
        SetPlaceholder(_globalsItem);
        SetPlaceholder(_systemsItem);
      } finally {
        _filling = false;
      }
    }

    void UpdateToolbar() {
      if (_tree == null) {
        return;
      }
      _instances.Clear();
      foreach (var id in _sessions) {
        _instances.AddItem($"Instance {id + 1}", id);
      }
      if (_sessions.Length == 0) {
        _instances.AddItem("No running game", -1);
      }
      _instances.Select(Math.Max(0, Array.IndexOf(_sessions, _session)));
      _instances.Disabled = _sessions.Length == 0;
      _runners.Disabled = _runners.ItemCount == 0;
      _frame.Select(_verified ? VerifiedItem : PredictedItem);
      _withMenu.Text = _with.Length == 0 ? "With" : $"With ({_with.Length})";
      _withoutMenu.Text = _without.Length == 0 ? "Without" : $"Without ({_without.Length})";
      _withMenu.Disabled = _withoutMenu.Disabled = _componentNames.Length == 0;
      _page.Text = _matching == 0 ? "0" : $"{_pageStart + 1}-{Math.Min(_pageStart + QuantumStateProtocol.PageSize, _matching)} of {_matching}";
      _previous.Disabled = _pageStart == 0;
      _next.Disabled = _pageStart + QuantumStateProtocol.PageSize >= _matching;
    }

    void UpdateTimer() {
      if (_timer == null) {
        return;
      }
      if (IsVisibleInTree()) {
        if (_timer.IsStopped()) {
          _timer.Start();
        }
      } else {
        _timer.Stop();
      }
    }

    void OnTimer() {
      if (_debugger == null || !IsInstanceValid(_debugger)) {
        return;
      }
      foreach (var id in _sessions) {
        if (!_debugger.IsActive(id)) {
          SessionEnded(id);
        }
      }
      if (_inFlight && ++_inFlightTicks >= InFlightTicks) {
        _inFlight = false; // no answer: the message was dropped
      }
      Pull(_debugger.Send);
    }

    void OnItemCollapsed(TreeItem item) {
      if (_filling || !item.Collapsed) {
        return;
      }
      if (item == _runnerItem || item == _globalsItem || item == _systemsItem || item.GetParent() == _entitiesItem) {
        _filling = true;
        try {
          SetPlaceholder(item); // folded: its dump and view link are not kept
          if (item.GetParent() == _entitiesItem) {
            SetViewLink(item, 0);
          }
        } finally {
          _filling = false;
        }
      }
    }

    void OnButtonClicked(TreeItem item, long column, long id, long mouseButtonIndex) {
      if (_debugger == null || !IsInstanceValid(_debugger)) {
        return;
      }
      if (id == ViewButton && column == QuantumStateDump.NameColumn && item.GetParent() == _entitiesItem) {
        InspectView(item, _debugger.Inspect);
      } else if (id == CommandButton && column == QuantumStateDump.ValueColumn) {
        SendCommand(item, _debugger.SendCommand);
      }
    }

    /// <summary>A system's checkbox was clicked: the game toggles the system, and the next reply shows its state.</summary>
    void OnItemEdited() {
      if (_filling || _tree.GetEdited() is not { } item || !IsSystem(item) || _debugger == null || !IsInstanceValid(_debugger)) {
        return;
      }
      SendCommand(item, _debugger.SendCommand);
    }

    void OnInstanceSelected(long index) {
      var id = _instances.GetItemId((int)index);
      if (id != _session && _sessions.Contains(id)) {
        Select(id);
        UpdateToolbar();
      }
    }

    void OnRunnerSelected(long index) {
      _runner = (int)index;
      _pageStart = 0;
      UpdateToolbar();
    }

    void OnFrameSelected(long index) {
      _verified = _frame.GetItemId((int)index) == VerifiedItem;
    }

    void OnWithPressed(long id) {
      _with = Toggle(_withMenu.GetPopup(), (int)id);
      _pageStart = 0;
      UpdateToolbar();
    }

    void OnWithoutPressed(long id) {
      _without = Toggle(_withoutMenu.GetPopup(), (int)id);
      _pageStart = 0;
      UpdateToolbar();
    }

    void OnPrevious() {
      _pageStart = Math.Max(0, _pageStart - QuantumStateProtocol.PageSize);
      UpdateToolbar();
    }

    void OnNext() {
      if (_pageStart + QuantumStateProtocol.PageSize < _matching) {
        _pageStart += QuantumStateProtocol.PageSize;
      }
      UpdateToolbar();
    }

    /// <summary>Lists every named component, checked when in <paramref name="ids"/>.</summary>
    void FillFilterMenu(PopupMenu menu, int[] ids) {
      menu.Clear();
      for (var id = 1; id < _componentNames.Length; ++id) {
        if (_componentNames[id].Length > 0) {
          menu.AddCheckItem(_componentNames[id], id);
          menu.SetItemChecked(menu.ItemCount - 1, ids.Contains(id));
        }
      }
    }

    /// <summary>Toggles the item <paramref name="id"/> of <paramref name="menu"/>; returns the checked ids.</summary>
    static int[] Toggle(PopupMenu menu, int id) {
      var index = menu.GetItemIndex(id);
      if (index >= 0) {
        menu.SetItemChecked(index, !menu.IsItemChecked(index));
      }
      return Enumerable.Range(0, menu.ItemCount).Where(menu.IsItemChecked).Select(menu.GetItemId).ToArray();
    }

    static ComponentSet ToSet(int[] ids) {
      var set = default(ComponentSet);
      foreach (var id in ids) {
        if (id > 0 && id < ComponentSet.MAX_COMPONENTS) {
          set.Add(id);
        }
      }
      return set;
    }

    static string[] RunnerLabels(string[] runners) {
      return runners.Select((id, index) => $"{index}: {id}").ToArray();
    }
  }
}
#endif
