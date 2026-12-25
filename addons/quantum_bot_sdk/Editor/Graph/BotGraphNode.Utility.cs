#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Linq;
  using Godot;

  /// <summary>The nodes of utility theory documents.</summary>
  public partial class BotGraphNode {
    void BuildConsideration(ConsiderationNode node) {
      BotStyle.SetTitleColor(this, BotStyle.Consideration);
      var id = node.Id;
      Row(new Label { Text = "Nested", HorizontalAlignment = HorizontalAlignment.Right, TooltipText = "Considerations that compete with each other while this one runs", MouseFilter = MouseFilterEnum.Pass },
        input: BotSlots.In, inputColor: BotStyle.FlowPort, output: BotSlots.Next, outputColor: BotStyle.FlowPort);
      foreach (var (name, text, tooltip) in new[] {
        (nameof(ConsiderationNode.BaseScore), "Base score", "Added to the score of the response curves"),
        (nameof(ConsiderationNode.Cooldown), "Cooldown", "Seconds after a decision for this consideration until it can be chosen again"),
        (nameof(ConsiderationNode.CooldownCancelsMomentum), "Cooldown ends momentum", ""),
        (nameof(ConsiderationNode.MomentumAmount), "Momentum", "Added to the rank while the consideration runs, so that it is not left at once"),
        (nameof(ConsiderationNode.MomentumDecay), "Momentum decay", "How much of the momentum goes away over time"),
        (nameof(ConsiderationNode.UseNestedMomentum), "Use nested momentum", "Take the highest momentum of the nested considerations"),
      }) {
        Row(Labeled(text, tooltip, Editors(_values.PropertiesOf(name))));
      }

      Row(GraphButton("Actions", BotGraphs.Actions, "What the agent does"));
      foreach (var (slot, text) in new[] { (BotSlots.OnEnter, "On Enter"), (BotSlots.OnUpdate, "On Update"), (BotSlots.OnExit, "On Exit") }) {
        if (BotEdits.Chain(Document, id, slot) is { Count: > 0 } actions) {
          Row(Detail($"{text}: {string.Join(", ", actions.Select(CaptionOf))}"));
        }
      }
      Row(GraphButton("Rank", BotGraphs.Rank, "Only the considerations with the highest rank compete. Without a function the rank is 0."));
      AddSource(BotSlots.Rank);
      Row(GraphButton("Commitment", BotGraphs.Commitment, "A function that keeps the agent at this consideration"));
      AddSource(BotSlots.Commitment);

      var curves = Document.Nodes.OfType<AssetNode>().Where(n => n.Graph == id + BotGraphs.Curves && n.Asset is ResponseCurve && !n.Muted).ToList();
      Row(GraphButton($"Response Curves ({curves.Count})", BotGraphs.Curves, "Their scores are multiplied. Without any, the score is the base score."));
      if (!node.Collapsed) {
        foreach (var curve in curves) {
          var asset = (ResponseCurve)curve.Asset;
          var input = BotEdits.Source(Document, curve.Id, nameof(ResponseCurve.Input));
          var factor = asset.MultiplyFactor == 1 ? "" : $"{asset.MultiplyFactor} × ";
          var view = new BotCurveEdit { CustomMinimumSize = new Vector2(120, 30) * _scale };
          var row = Labeled($"{factor}{(input == null ? "(no input)" : _editor.NameOf(input.Id))}", "", view);
          Row(row);
          view.SetKeys(BotCurves.KeysOf(asset.Curve));
        }
      }
      AddCollapseButton(node.Collapsed);

      void AddSource(string slot) {
        if (BotEdits.Source(Document, id, slot) is { } source) {
          Row(Detail(_editor.NameOf(source.Id)));
        }
      }
    }

    static string CaptionOf(BotNode node) => (node as AssetNode)?.Caption is { Length: > 0 } caption ? caption : node.Name;

    static Label Detail(string text) => new() { Text = text, HorizontalAlignment = HorizontalAlignment.Center, Modulate = new Color(1, 1, 1, 0.75f), MouseFilter = MouseFilterEnum.Ignore };

    Button GraphButton(string text, string graph, string tooltip) {
      var button = new Button { Text = text + "  ›", TooltipText = $"{tooltip}\nClick to open.", FocusMode = FocusModeEnum.None };
      var id = _item.Id;
      button.Pressed += () => _editor.Open(id + graph);
      return button;
    }

    /// <summary>The fixed node of the graph for actions, rank or commitment.</summary>
    void BuildEntry(ConsiderationNode node) {
      Title = node.Name;
      if (_editor.Graph.EndsWith(BotGraphs.Actions, StringComparison.Ordinal)) {
        BuildActionLists();
        return;
      }
      BotStyle.SetTitleColor(this, BotStyle.Entry);
      var (slot, type) = _editor.Graph.EndsWith(BotGraphs.Rank, StringComparison.Ordinal) ? (BotSlots.Rank, "Int32") : (BotSlots.Commitment, "Boolean");
      Row(new Label { Text = $"{slot} ({(type == "Int32" ? "Int" : "Bool")})", TooltipText = "Takes a function", MouseFilter = MouseFilterEnum.Pass }, input: slot, inputColor: BotStyle.OfValue(type));
    }

    /// <summary>The curve of a response curve node, with number fields for the selected key.</summary>
    void BuildCurve(ResponseCurve asset) {
      var id = _item.Id;
      var edit = new BotCurveEdit { IsEditable = true, CustomMinimumSize = new Vector2(270, 130) * _scale };
      Row(edit);
      edit.SetKeys(BotCurves.KeysOf(asset.Curve));
      edit.KeysChanged = keys => _editor.Edit("Change curve", d => {
        var curve = (ResponseCurve)((AssetNode)d.FindNode(id)).Asset;
        curve.Curve = BotCurves.Create(keys, curve.Curve.PreWrapMode, curve.Curve.PostWrapMode);
      }, refresh: false);

      var fields = new GridContainer { Columns = 2 };
      var isShowing = false;
      var time = Field("Time", v => edit.Keys[edit.Selected] with { Time = v });
      var value = Field("Value", v => edit.Keys[edit.Selected] with { Value = v });
      var before = Field("Slope in", v => edit.Keys[edit.Selected] with { InTangent = v });
      var after = Field("Slope out", v => edit.Keys[edit.Selected] with { OutTangent = v });
      Row(fields);
      edit.SelectionChanged = Show;
      Show();

      EditorSpinSlider Field(string label, Func<float, BotCurveKey> change) {
        var field = new EditorSpinSlider {
          Label = label, MinValue = -BotCurveEdit.MaxValue, MaxValue = BotCurveEdit.MaxValue, Step = 0.001, HideSlider = true, SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        field.ValueChanged += v => {
          if (!isShowing && edit.Selected >= 0) {
            edit.SetSelected(change((float)v));
          }
        };
        fields.AddChild(field);
        return field;
      }

      void Show() {
        isShowing = true;
        var key = edit.Selected >= 0 ? edit.Keys[edit.Selected] : default;
        foreach (var (field, number) in new[] { (time, key.Time), (value, key.Value), (before, key.InTangent), (after, key.OutTangent) }) {
          // A step has no slope.
          field.ReadOnly = edit.Selected < 0 || float.IsInfinity(number);
          field.Value = float.IsInfinity(number) ? 0 : number;
        }
        isShowing = false;
      }
    }
  }
}
#endif
