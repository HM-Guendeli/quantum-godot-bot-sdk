#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using Godot;

  /// <summary>
  /// Shows a response curve, and edits it unless it is a preview. Godot's own curve editor is not used: it knows no steps,
  /// and keeps an undo history apart from the document's.
  /// </summary>
  [Tool]
  public partial class BotCurveEdit : Control {
    enum Command {
      Smooth,
      Flat,
      Linear,
      Step,
      Delete,
      Add,
      Rise,
      Fall,
      SmoothRise,
      SmoothFall,
      Constant,
    }

    enum Grip {
      None,
      Key,
      InTangent,
      OutTangent,
    }

    /// <summary>The largest numbers a key can have: a deterministic number ends at 32767.</summary>
    public const float MaxValue = 30000;

    const float Radius = 5;
    const float HandleLength = 34;

    PopupMenu _menu;
    BotCurveKey[] _keys = Array.Empty<BotCurveKey>();
    Rect2 _range = new(0, 0, 1, 1);
    Vector2 _menuPoint;
    Grip _grip;
    bool _hasMoved;
    float _scale = 1;

    public bool IsEditable { get; init; }

    /// <summary>The index of the selected key, or -1.</summary>
    public int Selected { get; private set; } = -1;

    public BotCurveKey[] Keys => _keys;

    /// <summary>What the watched agent got from the curve last, or null.</summary>
    BotDebugCurve? _live;

    /// <summary>Called with the new keys after a change by the user.</summary>
    public Action<BotCurveKey[]> KeysChanged;

    /// <summary>Called when another key is selected, or the selected one changes.</summary>
    public Action SelectionChanged;

    public override void _Ready() {
      _scale = EditorInterface.Singleton.GetEditorScale();
      MouseFilter = IsEditable ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
      ClipContents = true;
      if (IsEditable) {
        TooltipText = "Double-click: add a key. Right-click: shapes and presets.\nDelete removes the selected key.";
        FocusMode = FocusModeEnum.Click;
        _menu = new PopupMenu();
        AddChild(_menu);
        _menu.IdPressed += id => Run((Command)id);
      }
    }

    /// <summary>Shows other keys. The selection stays when it still can.</summary>
    public void SetKeys(BotCurveKey[] keys) {
      _keys = keys;
      Selected = Math.Min(Selected, keys.Length - 1);
      Fit();
      QueueRedraw();
    }

    /// <summary>Marks the input that a running agent has, and shows its score.</summary>
    public void ShowLive(BotDebugCurve? live) {
      if (_live != live) {
        _live = live;
        QueueRedraw();
      }
    }

    // ---- places ----

    /// <summary>Shows the whole curve, and the scores from 0 to 1.</summary>
    void Fit() {
      if (_keys.Length == 0) {
        _range = new Rect2(0, 0, 1, 1);
        return;
      }
      var (left, right) = (_keys[0].Time, _keys[^1].Time);
      if (right - left < 0.001f) {
        (left, right) = (left - 0.5f, right + 0.5f);
      }
      var (low, high) = (0f, 1f);
      for (var i = 0; i <= 64; ++i) {
        var value = BotCurves.Evaluate(_keys, Mathf.Lerp(left, right, i / 64f));
        (low, high) = (Math.Min(low, value), Math.Max(high, value));
      }
      foreach (var key in _keys) {
        (low, high) = (Math.Min(low, key.Value), Math.Max(high, key.Value));
      }
      _range = new Rect2(left, low, right - left, high - low);
    }

    Rect2 Area => new Rect2(Vector2.Zero, Size).Grow(-(IsEditable ? 14 : 4) * _scale);

    Vector2 ToView(float time, float value) {
      var area = Area;
      return new Vector2(area.Position.X + (time - _range.Position.X) / _range.Size.X * area.Size.X, area.End.Y - (value - _range.Position.Y) / _range.Size.Y * area.Size.Y);
    }

    Vector2 ToCurve(Vector2 point) {
      var area = Area;
      return new Vector2(_range.Position.X + (point.X - area.Position.X) / area.Size.X * _range.Size.X, _range.Position.Y + (area.End.Y - point.Y) / area.Size.Y * _range.Size.Y);
    }

    /// <summary>Where the grip of a tangent is.</summary>
    Vector2 Handle(int index, bool isOut) {
      var key = _keys[index];
      var direction = ToView(key.Time + 1, key.Value + (isOut ? key.OutTangent : key.InTangent)) - ToView(key.Time, key.Value);
      return ToView(key.Time, key.Value) + direction.Normalized() * (isOut ? HandleLength : -HandleLength) * _scale;
    }

    bool HasHandle(int index, bool isOut) {
      return isOut ? index < _keys.Length - 1 && !float.IsInfinity(_keys[index].OutTangent) : index > 0 && !float.IsInfinity(_keys[index].InTangent) && !float.IsInfinity(_keys[index - 1].OutTangent);
    }

    // ---- drawing ----

    public override void _Draw() {
      DrawRect(new Rect2(Vector2.Zero, Size), new Color(0, 0, 0, 0.35f));
      var line = new Color(1, 1, 1, 0.12f);
      foreach (var value in new[] { 0f, 1f }) {
        DrawLine(new Vector2(0, ToView(0, value).Y), new Vector2(Size.X, ToView(0, value).Y), line);
      }
      var points = new List<Vector2> { new(0, ToView(0, _keys.Length > 0 ? _keys[0].Value : 0).Y) };
      for (var i = 0; i < _keys.Length; ++i) {
        points.Add(ToView(_keys[i].Time, _keys[i].Value));
        if (i + 1 == _keys.Length) {
          break;
        }
        for (var step = 1; step < 24; ++step) {
          var time = Mathf.Lerp(_keys[i].Time, _keys[i + 1].Time, step / 24f);
          points.Add(ToView(time, BotCurves.Evaluate(_keys, time)));
        }
        if (float.IsInfinity(_keys[i].OutTangent) || float.IsInfinity(_keys[i + 1].InTangent)) {
          points.Add(ToView(_keys[i + 1].Time, _keys[i].Value));
        }
      }
      points.Add(new Vector2(Size.X, ToView(0, _keys.Length > 0 ? _keys[^1].Value : 0).Y));
      DrawPolyline(points.ToArray(), BotStyle.CurveLine, 1.5f * _scale, true);
      if (_live is { } live && _keys.Length > 0) {
        // Inputs outside of the curve count as its ends.
        var x = Mathf.Clamp(ToView(live.Input * _keys[^1].Time, 0).X, _scale, Size.X - _scale);
        DrawLine(new Vector2(x, 0), new Vector2(x, Size.Y), BotStyle.Active, 2 * _scale);
        DrawString(GetThemeDefaultFont(), new Vector2(0, 11 * _scale), Text(live.Score), HorizontalAlignment.Right, Size.X - 4 * _scale, (int)(10 * _scale), BotStyle.Active);
      }
      if (!IsEditable) {
        return;
      }

      var font = GetThemeDefaultFont();
      var size = (int)(9 * _scale);
      var text = new Color(1, 1, 1, 0.5f);
      DrawString(font, new Vector2(3 * _scale, Size.Y - 3 * _scale), Text(_range.Position.X), HorizontalAlignment.Left, -1, size, text);
      DrawString(font, new Vector2(0, Size.Y - 3 * _scale), Text(_range.End.X), HorizontalAlignment.Right, Size.X - 3 * _scale, size, text);
      DrawString(font, new Vector2(3 * _scale, 10 * _scale), Text(_range.End.Y), HorizontalAlignment.Left, -1, size, text);
      if (Selected >= 0) {
        foreach (var isOut in new[] { false, true }.Where(o => HasHandle(Selected, o))) {
          DrawLine(ToView(_keys[Selected].Time, _keys[Selected].Value), Handle(Selected, isOut), text, _scale);
          DrawCircle(Handle(Selected, isOut), Radius * 0.7f * _scale, text);
        }
      }
      for (var i = 0; i < _keys.Length; ++i) {
        DrawCircle(ToView(_keys[i].Time, _keys[i].Value), Radius * _scale, i == Selected ? GetThemeColor("accent_color", "Editor") : new Color(0.9f, 0.9f, 0.9f), true, -1, true);
      }
    }

    static string Text(float number) => number.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    // ---- mouse and keys ----

    public override void _GuiInput(InputEvent @event) {
      if (!IsEditable) {
        return;
      }
      if (@event is InputEventMouseButton mouse) {
        if (mouse.ButtonIndex == MouseButton.Left && mouse.Pressed) {
          AcceptEvent();
          GrabFocus();
          Press(mouse.Position, mouse.DoubleClick);
        } else if (mouse.ButtonIndex == MouseButton.Left) {
          AcceptEvent();
          _grip = Grip.None;
          if (_hasMoved) {
            _hasMoved = false;
            Commit(_keys);
          }
        } else if (mouse.ButtonIndex == MouseButton.Right && mouse.Pressed) {
          AcceptEvent();
          GrabFocus();
          Select(KeyAt(mouse.Position));
          ShowMenu(mouse.Position);
        }
      } else if (@event is InputEventMouseMotion motion && _grip != Grip.None) {
        AcceptEvent();
        Move(motion.Position);
      } else if (@event is InputEventKey { Pressed: true, Keycode: Key.Delete or Key.Backspace } && Selected >= 0) {
        AcceptEvent();
        Run(Command.Delete);
      }
    }

    void Press(Vector2 position, bool isDouble) {
      _hasMoved = false;
      if (Selected >= 0) {
        foreach (var isOut in new[] { true, false }.Where(o => HasHandle(Selected, o))) {
          if (Handle(Selected, isOut).DistanceTo(position) <= Radius * 1.5f * _scale) {
            _grip = isOut ? Grip.OutTangent : Grip.InTangent;
            return;
          }
        }
      }
      var key = KeyAt(position);
      if (key < 0 && isDouble) {
        AddKey(position);
        return;
      }
      Select(key);
      _grip = key >= 0 ? Grip.Key : Grip.None;
    }

    int KeyAt(Vector2 position) {
      return Enumerable.Range(0, _keys.Length).Where(i => ToView(_keys[i].Time, _keys[i].Value).DistanceTo(position) <= Radius * 2 * _scale)
        .OrderBy(i => ToView(_keys[i].Time, _keys[i].Value).DistanceTo(position)).Append(-1).First();
    }

    void Select(int index) {
      if (Selected != index) {
        Selected = index;
        QueueRedraw();
        SelectionChanged?.Invoke();
      }
    }

    void Move(Vector2 position) {
      var at = ToCurve(position);
      var key = _keys[Selected];
      if (_grip == Grip.Key) {
        key = key with { Time = Between(Selected, Round(at.X, _range.Size.X)), Value = Round(at.Y, _range.Size.Y) };
      } else {
        var away = at - new Vector2(key.Time, key.Value);
        // The grip must stay on its side of the key.
        var width = Math.Max(_grip == Grip.OutTangent ? away.X : -away.X, _range.Size.X * 0.001f);
        var slope = Math.Clamp((_grip == Grip.OutTangent ? away.Y : -away.Y) / width, -MaxValue, MaxValue);
        var isBroken = Input.IsKeyPressed(Godot.Key.Shift) || float.IsInfinity(key.InTangent) || float.IsInfinity(key.OutTangent) || !Mathf.IsEqualApprox(key.InTangent, key.OutTangent);
        key = isBroken ? (_grip == Grip.OutTangent ? key with { OutTangent = slope } : key with { InTangent = slope }) : key with { InTangent = slope, OutTangent = slope };
      }
      _keys = Replace(Selected, key);
      _hasMoved = true;
      QueueRedraw();
      SelectionChanged?.Invoke();
    }

    /// <summary>Rounds to about a pixel, for numbers that are easy to read.</summary>
    static float Round(float value, float range) {
      var step = MathF.Pow(10, MathF.Floor(MathF.Log10(Math.Max(range, 0.001f))) - 2);
      return Math.Clamp(MathF.Round(value / step) * step, -MaxValue, MaxValue);
    }

    /// <summary>A time that keeps a key between its neighbours.</summary>
    float Between(int index, float time) {
      const float gap = 0.001f;
      var low = index > 0 ? _keys[index - 1].Time + gap : -MaxValue;
      var high = index < _keys.Length - 1 ? _keys[index + 1].Time - gap : MaxValue;
      return low > high ? _keys[index].Time : Math.Clamp(time, low, high);
    }

    BotCurveKey[] Replace(int index, BotCurveKey key) => _keys.Select((k, i) => i == index ? key : k).ToArray();

    // ---- changes ----

    /// <summary>Changes the selected key, for number fields beside the curve.</summary>
    public void SetSelected(BotCurveKey key) {
      if (Selected >= 0) {
        Commit(Replace(Selected, key with { Time = Between(Selected, key.Time) }));
      }
    }

    void Commit(BotCurveKey[] keys) {
      SetKeys(keys);
      SelectionChanged?.Invoke();
      KeysChanged?.Invoke(keys);
    }

    void AddKey(Vector2 position) {
      var at = ToCurve(position);
      var time = Round(at.X, _range.Size.X);
      if (_keys.Any(k => Math.Abs(k.Time - time) < 0.001f)) {
        return;
      }
      var keys = _keys.Append(new BotCurveKey(time, Round(at.Y, _range.Size.Y), 0, 0)).OrderBy(k => k.Time).ToArray();
      var index = Array.FindIndex(keys, k => k.Time == time);
      keys[index] = Smooth(keys, index);
      Selected = index;
      Commit(keys);
    }

    /// <summary>A key with the slope from the key before it to the one after it.</summary>
    static BotCurveKey Smooth(BotCurveKey[] keys, int index) {
      var (left, right) = (keys[Math.Max(index - 1, 0)], keys[Math.Min(index + 1, keys.Length - 1)]);
      var slope = Slope(left, right);
      return keys[index] with { InTangent = slope, OutTangent = slope };
    }

    static float Slope(BotCurveKey left, BotCurveKey right) => right.Time > left.Time ? (right.Value - left.Value) / (right.Time - left.Time) : 0;

    void ShowMenu(Vector2 position) {
      _menuPoint = position;
      _menu.Clear();
      if (Selected >= 0) {
        _menu.AddItem("Smooth", (int)Command.Smooth);
        _menu.AddItem("Flat", (int)Command.Flat);
        _menu.AddItem("Straight Lines", (int)Command.Linear);
        _menu.AddItem("Step to the Next Key", (int)Command.Step);
        _menu.AddSeparator();
        _menu.AddItem("Delete Key", (int)Command.Delete);
      } else {
        _menu.AddItem("Add Key", (int)Command.Add);
        _menu.AddSeparator("Presets");
        _menu.AddItem("Rising Line", (int)Command.Rise);
        _menu.AddItem("Falling Line", (int)Command.Fall);
        _menu.AddItem("Smooth Rise", (int)Command.SmoothRise);
        _menu.AddItem("Smooth Fall", (int)Command.SmoothFall);
        _menu.AddItem("Always 1", (int)Command.Constant);
      }
      _menu.ResetSize();
      _menu.Popup(new Rect2I(BotStyle.PopupPosition(this, position), Vector2I.Zero));
    }

    void Run(Command command) {
      if (Selected >= 0) {
        var key = _keys[Selected];
        var (before, after) = (Selected > 0 ? _keys[Selected - 1] : key, Selected < _keys.Length - 1 ? _keys[Selected + 1] : key);
        switch (command) {
          case Command.Smooth:
            SetSelected(Smooth(_keys, Selected));
            break;
          case Command.Flat:
            SetSelected(key with { InTangent = 0, OutTangent = 0 });
            break;
          case Command.Linear:
            SetSelected(key with { InTangent = Slope(before, key), OutTangent = Slope(key, after) });
            break;
          case Command.Step:
            SetSelected(key with { OutTangent = float.PositiveInfinity });
            break;
          case Command.Delete when _keys.Length > 1:
            var keys = _keys.Where((_, i) => i != Selected).ToArray();
            Selected = -1;
            Commit(keys);
            break;
        }
        return;
      }
      if (command == Command.Add) {
        AddKey(_menuPoint);
        return;
      }
      // A preset keeps the range of inputs.
      var (left, right) = _keys.Length > 1 ? (_keys[0].Time, _keys[^1].Time) : (0f, 1f);
      var (from, to) = command switch {
        Command.Rise or Command.SmoothRise => (0f, 1f),
        Command.Fall or Command.SmoothFall => (1f, 0f),
        _ => (1f, 1f),
      };
      var slope = command is Command.Rise or Command.Fall ? (to - from) / (right - left) : 0;
      Commit(new[] { new BotCurveKey(left, from, slope, slope), new BotCurveKey(right, to, slope, slope) });
    }
  }
}
#endif
