#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System.Collections.Generic;
  using System.Linq;
  using System.Reflection;
  using Godot;
  using GDictionary = Godot.Collections.Dictionary;

  /// <summary>
  /// A node on the canvas. It is built once from its item and replaced when the document changes. Its name is the id of the
  /// item; the node with the action lists of a state, or the event and decision of a transition, has the id of the owner.
  /// </summary>
  [Tool]
  public partial class BotGraphNode : GraphNode {
    /// <summary>The slot of an output that leads transitions out, followed by the transition's id, or nothing for a new one.</summary>
    public const string TransitionPrefix = "Transition/";

    /// <summary>The slot of the port that stands for all transitions of a collapsed node.</summary>
    public const string AllTransitions = "Transitions";

    readonly List<EditorProperty> _editors = new();
    BotEditor _editor;
    BotNode _item;
    BotInspected _values;
    float _scale = 1;

    /// <summary>The slots of the ports on each side, from top to bottom.</summary>
    public List<string> InputSlots { get; } = new();
    public List<string> OutputSlots { get; } = new();

    /// <summary>Whether this is the fixed node of the open graph, which stands for the graph's owner.</summary>
    public bool IsEntry { get; private set; }

    BotDocument Document => _editor.Document;

    /// <summary>Fills the node, which is on the canvas already, for the editor's theme.</summary>
    public void Build(BotEditor editor, BotNode item, bool isEntry, string error) {
      _editor = editor;
      _item = item;
      _values = new BotInspected(editor.Asset, item.Id);
      _scale = EditorInterface.Singleton.GetEditorScale();
      IsEntry = isEntry;
      Name = item.Id;
      var (x, y) = (isEntry ? BotEdits.Entry(item, editor.Graph) : null) ?? (item.X, item.Y);
      PositionOffset = new Vector2(x, y) * _scale;
      Title = item.Name;
      switch (item) {
        case StateNode state when isEntry:
          BuildEntry(state);
          break;
        case TransitionNode transition when isEntry:
          BuildEntry(transition);
          break;
        case AssetNode node when isEntry:
          BuildEntry(node);
          break;
        case ConsiderationNode consideration when isEntry:
          BuildEntry(consideration);
          break;
        case ConsiderationNode consideration:
          BuildConsideration(consideration);
          break;
        case RootNode:
          BuildRoot();
          break;
        case SharedTreeNode shared:
          BuildSharedTree(shared);
          break;
        case StateNode state:
          BuildState(state);
          break;
        case TransitionSetNode set:
          BuildSet(set);
          break;
        case PortalNode portal:
          BuildPortal(portal);
          break;
        case VariableNode variable:
          BuildVariable(variable);
          break;
        case AssetNode asset:
          BuildAsset(asset);
          break;
        default:
          Row(new Label { Text = "Cannot be shown here" });
          break;
      }
      if (error != null) {
        BotStyle.SetTitleColor(this, BotStyle.Missing);
        TooltipText = error;
      }
      if (!isEntry && (item.Muted || BotTree.ParentLink(Document, item.Id) is { Muted: true })) {
        Modulate = new Color(1, 1, 1, 0.45f);
        Title += "  (muted)";
      }
    }

    /// <summary>Shows the current values after one of them changed.</summary>
    public void UpdateValues() {
      foreach (var editor in _editors) {
        editor.UpdateProperty();
      }
    }

    // ---- kinds of nodes ----

    void BuildEntry(StateNode state) {
      Title = $"{state.Name}: actions";
      BuildActionLists();
    }

    void BuildActionLists() {
      BotStyle.SetTitleColor(this, BotStyle.Entry);
      foreach (var (slot, text) in new[] { (BotSlots.OnEnter, "On Enter"), (BotSlots.OnUpdate, "On Update"), (BotSlots.OnExit, "On Exit") }) {
        Row(new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Right }, output: slot, outputColor: BotStyle.ActionPort);
      }
    }

    void BuildEntry(TransitionNode transition) {
      Title = $"{NameOf(transition.From)} → {NameOf(transition.To)}";
      BotStyle.SetTitleColor(this, BotStyle.Entry);
      Row(new Label { Text = "Decision" }, input: BotSlots.Decision, inputColor: BotStyle.DecisionPort);

      var events = new OptionButton { TooltipText = "The transition is only looked at when this event is triggered.\nEvents can also be dragged here from the outline.", FitToLongestItem = false };
      events.AddItem("(no event)");
      var variables = Document.Variables.Where(v => v.Scope == BotVariableScope.Event).OrderBy(v => v.Name).ToList();
      foreach (var variable in variables) {
        events.AddItem(variable.Name);
      }
      var id = transition.Id;
      events.Selected = variables.FindIndex(v => v.Id == transition.Event) + 1;
      events.ItemSelected += index => _editor.Edit("Set event", d => ((TransitionNode)d.FindNode(id)).Event = index == 0 ? "" : variables[(int)index - 1].Id);
      Row(Labeled("Event", "", events));

      Row(Labeled("Priority", "Transitions with a higher priority are looked at first.", Editors(_values.PropertiesOf(nameof(TransitionNode.Priority)))));
      if (transition.Event.Length == 0 && Document.Links.All(l => l.To != transition.Id)) {
        Row(new Label { Text = "No decision, no event:\nalways taken" });
      }
    }

    void BuildState(StateNode state) {
      BotStyle.SetTitleColor(this, state.IsDefault ? BotStyle.DefaultState : BotStyle.State);
      Title = (state.IsDefault ? "▶ " : "") + state.Name;
      TooltipText = state.IsDefault ? "The default state: its graph starts here." : "";
      var children = BotEdits.States(Document, state.Id).Count();
      var actions = Document.Nodes.Count(n => n.Graph == state.Id && n is AssetNode { Asset: AIAction });
      var summary = $"{Count(actions, "action")}{(children > 0 ? $", {Count(children, "child state")}" : "")}";
      BuildTransitions(state.Collapsed, summary, true);
      AddCollapseButton(state.Collapsed);
    }

    void BuildSet(TransitionSetNode set) {
      BotStyle.SetTitleColor(this, set.IsAny ? BotStyle.Any : BotStyle.Set);
      BuildTransitions(set.Collapsed, set.IsAny ? "" : "Transition set", !set.IsAny);
      AddCollapseButton(set.Collapsed);
      if (!set.IsAny) {
        return;
      }
      var id = set.Id;
      var states = new MenuButton {
        Text = set.States.Length > 0 ? $"{(set.OnlyListed ? "Only" : "All but")}: {string.Join(", ", set.States.Select(NameOf))}" : set.OnlyListed ? "Only: (no state)" : "All states",
        TooltipText = "The states of this graph that get these transitions", Flat = false, Alignment = HorizontalAlignment.Left,
      };
      var menu = states.GetPopup();
      menu.AddRadioCheckItem("All states but the checked ones", 0);
      menu.AddRadioCheckItem("Only the checked states", 1);
      menu.SetItemChecked(set.OnlyListed ? 1 : 0, true);
      menu.AddSeparator();
      var all = BotEdits.States(Document, set.Graph).ToList();
      foreach (var state in all) {
        menu.AddCheckItem(state.Name, 2 + all.IndexOf(state));
        menu.SetItemChecked(menu.ItemCount - 1, set.States.Contains(state.Id));
      }
      menu.IdPressed += pressed => _editor.Edit("Set states of ANY", d => {
        var target = (TransitionSetNode)d.FindNode(id);
        if (pressed < 2) {
          target.OnlyListed = pressed == 1;
          return;
        }
        var state = all[(int)pressed - 2].Id;
        target.States = target.States.Contains(state) ? target.States.Where(s => s != state).ToArray() : target.States.Append(state).ToArray();
      });
      Row(states);
    }

    void BuildPortal(PortalNode portal) {
      BotStyle.SetTitleColor(this, BotStyle.Portal);
      Title = "Portal";
      var id = portal.Id;
      var states = Document.Nodes.OfType<StateNode>().Select(s => (s.Id, Path: string.Join(" / ", BotEdits.Path(Document, s.Id).Skip(1).Select(NameOf)))).OrderBy(s => s.Path).ToList();
      var target = new OptionButton { FitToLongestItem = false, CustomMinimumSize = new Vector2(140 * _scale, 0), TooltipText = "The state that transitions to this portal enter" };
      target.AddItem("(pick a state)");
      foreach (var state in states) {
        target.AddItem(state.Path);
      }
      target.Selected = states.FindIndex(s => s.Id == portal.Target) + 1;
      target.ItemSelected += index => _editor.Edit("Set portal target", d => ((PortalNode)d.FindNode(id)).Target = index == 0 ? "" : states[(int)index - 1].Id);
      Row(target, input: BotSlots.In, inputColor: BotStyle.FlowPort);
    }

    void BuildVariable(VariableNode node) {
      var variable = Document.FindVariable(node.Variable);
      if (variable == null) {
        BotStyle.SetTitleColor(this, BotStyle.Missing);
        Row(new Label { Text = "This variable no longer exists" });
        return;
      }
      Title = variable.Name;
      BotStyle.SetTitleColor(this, BotStyle.Of(variable.Scope));
      foreach (var slot in BotSlotRules.Outputs(Document, node)) {
        var isKey = slot == BotSlots.Key;
        var text = isKey ? "Key" : variable.Scope == BotVariableScope.Event ? "Event name" : $"{variable.Type}{ValueText(variable)}";
        Row(new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Right }, output: slot, outputColor: BotStyle.OfValue(isKey ? "Key" : variable.Type.ToString()));
      }
    }

    void BuildAsset(AssetNode node) {
      if (node.Asset == null) {
        BotStyle.SetTitleColor(this, BotStyle.Missing);
        Row(new Label { Text = $"The game has no class\n{node.MissingClass}.\nThe values are kept." });
        return;
      }
      var type = node.Asset.GetType();
      Title = string.IsNullOrEmpty(node.Name) ? type.Name : node.Name;
      TooltipText = type.GetCustomAttribute<BotSDKTooltipAttribute>()?.Text ?? "";
      switch (node.Asset) {
        case AIAction:
          BotStyle.SetTitleColor(this, BotStyle.Action);
          Row(new Label { Text = Title == type.Name ? "" : type.Name, HorizontalAlignment = HorizontalAlignment.Center }, input: BotSlots.In, inputColor: BotStyle.ActionPort,
            output: BotSlots.Next, outputColor: BotStyle.ActionPort);
          break;
        case BTComposite or BTLeaf:
          BuildTreeNode((BTNode)node.Asset, type.Name);
          break;
        case BTDecorator:
          BuildChained(type.Name, BotStyle.Decorator, BotStyle.DecoratorPort);
          break;
        case BTService:
          BuildChained(type.Name, BotStyle.Service, BotStyle.ServicePort);
          break;
        case HFSMDecision:
          BotStyle.SetTitleColor(this, BotStyle.Decision);
          Row(new Label { Text = Title == type.Name ? "Decision" : type.Name, HorizontalAlignment = HorizontalAlignment.Right }, output: BotSlots.Result, outputColor: BotStyle.DecisionPort);
          break;
        case ResponseCurve curve:
          BotStyle.SetTitleColor(this, BotStyle.Curve);
          BuildCurve(curve);
          break;
        case AIFunction:
          BotStyle.SetTitleColor(this, BotStyle.Function);
          var result = BotObjects.FunctionResultType(type)?.Name ?? "";
          Row(new Label { Text = result, HorizontalAlignment = HorizontalAlignment.Right }, output: BotSlots.Result, outputColor: BotStyle.OfValue(result));
          break;
      }
      if (node.Caption.Length > 0) {
        Row(new Label { Text = node.Caption });
      }
      if (node.Asset is HFSMLogicalDecision) {
        for (var i = 0; i < BotSlotRules.OperandSlots(Document, node.Id, node.Asset); ++i) {
          Row(new Label { Text = $"Decision {i + 1}" }, input: BotSlots.DecisionsPrefix + i, inputColor: BotStyle.DecisionPort);
        }
      }
      foreach (var field in BotSlotRules.Fields(node.Asset).Where(f => f.FieldType != typeof(FPAnimationCurve) || node.Asset is not ResponseCurve)) {
        BuildField(field);
      }
    }

    void BuildField(FieldInfo field) {
      var tooltip = field.GetCustomAttribute<BotSDKTooltipAttribute>()?.Text ?? "";
      var value = BotObjects.ParamValueType(field.FieldType) ?? field.FieldType;
      var type = BotSlotRules.IsKey(field) ? "Key" : value.Name.Split('`')[0];
      tooltip = $"{type}{(tooltip.Length > 0 ? $": {tooltip}" : "")}";
      Control content;
      if (Document.Links.Any(l => l.To == _item.Id && l.ToSlot == field.Name)) {
        content = Labeled(field.Name, tooltip, null);
      } else if (_values.PropertiesOf(field.Name) is { Count: > 0 } properties) {
        if (!BotSlotRules.IsLinkable(field) || properties.Count > 3) {
          var button = new Button { Text = "In the inspector..." };
          button.Pressed += () => _editor.Inspect(_item.Id);
          content = Labeled(field.Name, tooltip, button);
        } else {
          content = Labeled(field.Name, tooltip, Editors(properties));
        }
      } else {
        content = Labeled(field.Name, tooltip, new Label { Text = "link", Modulate = new Color(1, 1, 1, 0.5f) });
      }
      Row(content, input: BotSlotRules.IsLinkable(field) ? field.Name : null, inputColor: BotStyle.OfValue(type));
    }

    // ---- transitions ----

    void BuildTransitions(bool collapsed, string summary, bool hasInput) {
      var transitions = Document.Nodes.OfType<TransitionNode>().Where(t => t.From == _item.Id).ToList();
      var first = new Label { Text = collapsed && transitions.Count > 0 ? $"{summary}{(summary.Length > 0 ? ", " : "")}{Count(transitions.Count, "transition")}" : summary };
      var all = collapsed ? AllTransitions : null;
      Row(first, input: hasInput ? BotSlots.In : null, inputColor: BotStyle.FlowPort, output: all, outputColor: BotStyle.FlowPort);
      if (collapsed) {
        return;
      }
      foreach (var transition in transitions) {
        var button = new Button {
          Text = _editor.Describe(transition), Flat = true, Alignment = HorizontalAlignment.Right, ClipText = false,
          TooltipText = $"To {NameOf(transition.To)}. Double-click to open.", FocusMode = FocusModeEnum.None,
        };
        var id = transition.Id;
        button.ButtonDown += () => _editor.Canvas.SelectTransition(id);
        button.GuiInput += input => {
          if (input is InputEventMouseButton { Pressed: true } mouse) {
            if (mouse.ButtonIndex == MouseButton.Right) {
              button.AcceptEvent();
              _editor.Canvas.ShowTransitionMenu(id);
            } else if (mouse.DoubleClick) {
              button.AcceptEvent();
              _editor.Open(id);
            }
          }
        };
        if (_editor.Canvas.SelectedTransition == id) {
          button.AddThemeColorOverride("font_color", GetThemeColor("accent_color", "Editor"));
        }
        Row(button, output: TransitionPrefix + id, outputColor: _editor.Canvas.ColorOf(transition));
      }
      Row(new Label { Text = "new transition", HorizontalAlignment = HorizontalAlignment.Right, Modulate = new Color(1, 1, 1, 0.5f), TooltipText = "Drag from the port to a state" },
        output: TransitionPrefix, outputColor: BotStyle.OpenPort);
    }

    void AddCollapseButton(bool collapsed) {
      var id = _item.Id;
      var button = new Button { Text = collapsed ? "+" : "–", Flat = true, TooltipText = collapsed ? "Expand" : "Collapse", FocusMode = FocusModeEnum.None };
      button.Pressed += () => _editor.Edit(collapsed ? "Expand node" : "Collapse node", d => {
        switch (d.FindNode(id)) {
          case StateNode state:
            state.Collapsed = !collapsed;
            break;
          case TransitionSetNode set:
            set.Collapsed = !collapsed;
            break;
          case ConsiderationNode consideration:
            consideration.Collapsed = !collapsed;
            break;
        }
      });
      GetTitlebarHBox().AddChild(button);
    }

    // ---- rows ----

    void Row(Control content, string input = null, Color inputColor = default, string output = null, Color outputColor = default) {
      var index = GetChildCount();
      AddChild(content);
      SetSlot(index, input != null, input == null ? 0 : (int)KindOf(input), inputColor, output != null, output == null ? 0 : (int)KindOf(output), outputColor);
      if (input != null) {
        InputSlots.Add(input);
      }
      if (output != null) {
        OutputSlots.Add(output);
      }
    }

    BotSlotKind KindOf(string slot) => slot.StartsWith(TransitionPrefix) || slot == AllTransitions ? BotSlotKind.Flow : BotSlotRules.KindOf(_item, slot);

    HBoxContainer Labeled(string text, string tooltip, Control content) {
      var row = new HBoxContainer { TooltipText = tooltip };
      row.AddChild(new Label { Text = text, SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = tooltip, MouseFilter = MouseFilterEnum.Pass });
      if (content != null) {
        content.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(content);
      }
      return row;
    }

    /// <summary>The inspector's own editors for some properties of the item.</summary>
    Control Editors(List<GDictionary> properties) {
      var box = new HBoxContainer { CustomMinimumSize = new Vector2(110 * _scale, 0) };
      foreach (var property in properties) {
        var name = property["name"].AsString();
        var editor = EditorInspector.InstantiatePropertyEditor(_values, (Variant.Type)property["type"].AsInt32(), name,
          (PropertyHint)property.GetValueOrDefault("hint", 0).AsInt32(), property.GetValueOrDefault("hint_string", "").AsString(), (uint)PropertyUsageFlags.Editor);
        if (editor == null) {
          continue;
        }
        editor.SetObjectAndProperty(_values, name);
        editor.Label = "";
        editor.DrawLabel = false;
        editor.DrawBackground = false;
        editor.NameSplitRatio = 0;
        editor.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        editor.PropertyChanged += OnPropertyChanged;
        box.AddChild(editor);
        editor.UpdateProperty();
        _editors.Add(editor);
      }
      return box;
    }

    void OnPropertyChanged(StringName property, Variant value, StringName field, bool changing) {
      // The canvas stays as it is: replacing this node would take the focus from the field.
      _editor.Edit($"Set {property}", _ => _values.SetValue(property, value), refresh: false);
      UpdateValues();
    }

    // ---- texts ----

    string NameOf(string id) => _editor.NameOf(id);

    static string Count(int count, string what) => $"{count} {what}{(count == 1 ? "" : "s")}";

    static string ValueText(BotVariable variable) {
      if (!variable.HasDefault) {
        return "";
      }
      return variable.Type == AIConfig.EValueType.AssetRef ? "" : $" = {BotObjects.ValueOf(variable.Type, variable.Default)}";
    }
  }
}
#endif
