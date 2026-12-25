#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System.Collections.Generic;
  using System.Globalization;
  using Godot;

  /// <summary>What a running agent does at the node: a frame in the colour of its status, coloured links, and the numbers of a consideration above it.</summary>
  public partial class BotGraphNode {
    /// <summary>The decorators and services in the rows of a composite or leaf, with their own colours.</summary>
    readonly List<(string Id, Label Label, Color Color)> _liveItems = new();

    /// <summary>The curves by the ids of their nodes.</summary>
    readonly List<(string Id, BotCurveEdit Curve)> _liveCurves = new();

    BotLive _live;
    BotDebugStatus _liveStatus;
    string _liveText = "";
    float? _liveProgress;

    /// <summary>The width of the frame. It gets wider when the view is zoomed out, so that it can still be seen.</summary>
    float _frameWidth;

    /// <summary>The own colours of the ports that show something now.</summary>
    readonly Dictionary<int, Color> _portColors = new();

    /// <summary>Shows what the agent does, or nothing.</summary>
    public void ShowLive(BotLive live) {
      if (live == null && _live == null) {
        return;
      }
      _live = live;
      var node = live?.Of(_item.Id);
      var status = node?.Status ?? BotDebugStatus.None;
      var text = node == null || _item is not ConsiderationNode ? "" : TextOf(node);
      // A service keeps its last progress when the node it belongs to ends.
      var progress = _item is AssetNode { Asset: BTService } && live?.Of(BotEdits.Owner(_item.Graph))?.Status == BotDebugStatus.Active ? node?.Progress : null;
      var width = 3 * _scale / Mathf.Clamp(_editor.Canvas.Zoom, 0.12f, 1);
      if (status != _liveStatus || (status != BotDebugStatus.None && width != _frameWidth) || text != _liveText || progress != _liveProgress) {
        (_liveStatus, _liveText, _liveProgress, _frameWidth) = (status, text, progress, width);
        QueueRedraw();
      }
      if (IsInTree && !IsEntry) {
        ColorPort(false, InputSlots.IndexOf(BotSlots.In), status == BotDebugStatus.None ? null : BotStyle.Of(status));
      }
      for (var i = 0; i < OutputSlots.Count; ++i) {
        var age = OutputSlots[i].StartsWith(TransitionPrefix, System.StringComparison.Ordinal) ? live?.AgeOf(OutputSlots[i][TransitionPrefix.Length..]) ?? -1
          : OutputSlots[i] == AllTransitions ? LatestTransition(live) : -1;
        // The older a transition is, the weaker is its colour.
        ColorPort(true, i, age < 0 ? null : BotStyle.FlowPort.Lerp(BotStyle.Active, 1 - 0.35f * age));
      }
      foreach (var (id, label, color) in _liveItems) {
        var item = live?.Of(id);
        var wanted = item?.Check is { } check ? check ? BotStyle.Success : BotStyle.Failure : color;
        if (label.GetThemeColor("font_color") != wanted) {
          label.AddThemeColorOverride("font_color", wanted);
        }
      }
      foreach (var (id, curve) in _liveCurves) {
        curve.ShowLive(live?.CurveOf(id));
      }
    }

    int LatestTransition(BotLive live) {
      var latest = -1;
      foreach (var node in Document.Nodes) {
        if (live != null && node is TransitionNode transition && transition.From == _item.Id && live.AgeOf(transition.Id) is >= 0 and var age && (latest < 0 || age < latest)) {
          latest = age;
        }
      }
      return latest;
    }

    /// <summary>Gives a port, and with it the end of its link, a colour. Null brings the own one back.</summary>
    void ColorPort(bool isOutput, int port, Color? color) {
      var key = isOutput ? port : -1 - port;
      if (port < 0 || (color == null && !_portColors.ContainsKey(key))) {
        return;
      }
      var slot = isOutput ? GetOutputPortSlot(port) : GetInputPortSlot(port);
      var now = isOutput ? GetSlotColorRight(slot) : GetSlotColorLeft(slot);
      if (color != null) {
        _portColors.TryAdd(key, now);
      } else {
        _portColors.Remove(key, out var own);
        color = own;
      }
      if (now == color) {
        return;
      }
      if (isOutput) {
        SetSlotColorRight(slot, color.Value);
      } else {
        SetSlotColorLeft(slot, color.Value);
      }
    }

    static string TextOf(BotDebugNode node) {
      var parts = new List<string>();
      if (node.Rank is { } rank) {
        parts.Add($"Rank {rank}{(node.HasMomentum ? " (momentum)" : "")}");
      }
      if (node.Score is { } score) {
        parts.Add($"Score {score.ToString("0.00", CultureInfo.InvariantCulture)}");
      }
      if (node.Cooldown is { } cooldown) {
        parts.Add($"Cooldown {cooldown.ToString("0.0", CultureInfo.InvariantCulture)} s");
      }
      return string.Join("   ", parts);
    }

    public override void _Draw() {
      if (_liveStatus != BotDebugStatus.None) {
        var frame = new StyleBoxFlat { DrawCenter = false, BorderColor = BotStyle.Of(_liveStatus), AntiAliasing = true };
        frame.SetBorderWidthAll((int)_frameWidth);
        frame.SetCornerRadiusAll((int)(5 * _scale));
        DrawStyleBox(frame, new Rect2(Vector2.Zero, Size).Grow(_frameWidth));
      }
      if (_liveText.Length > 0) {
        var size = (int)(13 * _scale);
        DrawString(GetThemeDefaultFont(), new Vector2(0, -8 * _scale), _liveText, HorizontalAlignment.Left, -1, size, _liveStatus == BotDebugStatus.Active ? BotStyle.Active : BotStyle.FlowPort);
      }
      if (_liveProgress is { } progress) {
        var bar = new Rect2(0, Size.Y + 3 * _scale, Size.X, 4 * _scale);
        DrawRect(bar, new Color(0, 0, 0, 0.4f));
        DrawRect(bar with { Size = new Vector2(bar.Size.X * Mathf.Clamp(progress, 0, 1), bar.Size.Y) }, BotStyle.ServicePort);
      }
    }
  }
}
#endif
