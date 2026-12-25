#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using System.Globalization;
  using System.Linq;
  using System.Text;
  using Godot;

  /// <summary>
  /// The "Quantum Frame Diff" bottom panel, Unity's Frame Differ window (<c>QuantumEditorFrameDifferWindow</c>): after a
  /// checksum error in a game run from the editor, the frame dumps of every client (<see cref="QuantumFrameDumpSender"/>
  /// sends each as a <see cref="QuantumStateProtocol.DumpMessage"/>) side by side, one column per client, aligned and
  /// compared with a reference client's dump (the lowest actor id until another is picked) by
  /// <see cref="QuantumFrameDiff"/>. Lines that differ from the reference
  /// have Unity's backgrounds: orange modified, green added, red removed; empty rows keep the columns aligned, and the
  /// columns scroll together. The toolbar picks the dump set (instance, runner and frame; a new set is shown and reveals
  /// the panel, as Unity opens its window), the reference client, moves to the previous or next differing row, and
  /// clears the dumps. The dumps are kept in Variant fields, so an editor assembly reload keeps them. Added and removed
  /// by <see cref="QuantumEditorPlugin"/>, fed by <see cref="QuantumStateDebugger"/>. The dumps and nicknames come from
  /// other players, so they are shown with their invisible characters escaped (<see cref="AppendEscaped"/>). Editor main
  /// thread.
  /// </summary>
  [Tool]
  public partial class QuantumFrameDiffPanel : EditorDock {
    /// <summary>The title of the panel's tab.</summary>
    internal const string PanelTitle = "Quantum Frame Diff";

    /// <summary>The summary while there is no dump.</summary>
    internal const string NoDumpsText = "No frame dumps: they come after a checksum error in an online game run from the editor.";

    /// <summary>The background of a line that differs from the reference's (Unity's colours).</summary>
    internal static readonly Color ModifiedColor = new(1, 0.6f, 0, 0.25f);

    /// <summary>The background of a line only this client has.</summary>
    internal static readonly Color AddedColor = new(0, 1, 0, 0.25f);

    /// <summary>The background of a row where only the reference has a line.</summary>
    internal static readonly Color RemovedColor = new(1, 0, 0, 0.25f);

    // Saved and restored by Godot across an assembly reload, as every field of a Variant type is; the controls are
    // children, which the reload keeps. One entry per received dump, in arrival order. The dumps stay Quantum's
    // compressed bytes, as they came: a saved string would end at its first NUL (the known issue in AppendEscaped).
    int[] _dumpSessions = Array.Empty<int>();
    string[] _dumpRunners = Array.Empty<string>();
    int[] _dumpFrames = Array.Empty<int>();
    int[] _dumpActors = Array.Empty<int>();
    string[] _dumpNames = Array.Empty<string>();
    Godot.Collections.Array<byte[]> _dumps = new();
    int _set = -1;
    int _referenceActor = -1;
    OptionButton _sets;
    OptionButton _references;
    Button _previous;
    Button _next;
    Button _clear;
    Label _summary;
    HBoxContainer _columns;
    bool _scrolling;

    /// <summary>Not a Variant type: computed again when needed after an assembly reload.</summary>
    QuantumFrameDiff _diff;

    /// <summary>Godot creates editor scripts through this constructor, also after an assembly reload.</summary>
    public QuantumFrameDiffPanel() {
      Title = PanelTitle;
      DefaultSlot = DockSlot.Bottom;
      AvailableLayouts = DockLayout.Horizontal | DockLayout.Floating;
    }

    /// <summary>The number of received dumps.</summary>
    internal int DumpCount => _dumps.Count;

    /// <summary>The shown set's index in <see cref="Sets"/>, -1 when there is none.</summary>
    internal int SelectedSet => _set;

    /// <summary>The dump sets (debugger session, runner id, frame number), in the order their first dump came.</summary>
    internal IReadOnlyList<(int Session, string Runner, int Frame)> Sets =>
      Enumerable.Range(0, DumpCount).Select(i => (_dumpSessions[i], _dumpRunners[i], _dumpFrames[i])).Distinct().ToList();

    /// <summary>The diff of the shown set, null when no set is shown.</summary>
    internal QuantumFrameDiff Diff => EnsureDiff();

    /// <summary>The actor ids of the shown set's columns, in column order.</summary>
    internal int[] ShownActors => Shown().Select(i => _dumpActors[i]).ToArray();

    /// <summary>The toolbar's summary line.</summary>
    internal Label Summary => _summary;

    /// <summary>The reference client picker; its item ids are actor ids.</summary>
    internal OptionButton References => _references;

    /// <summary>The number of shown columns.</summary>
    internal int ColumnCount => _columns?.GetChildCount() ?? 0;

    /// <summary>The header of column <paramref name="column"/>.</summary>
    internal Label Header(int column) => _columns.GetChild(column).GetChild<Label>(0);

    /// <summary>The text of column <paramref name="column"/>.</summary>
    internal TextEdit Text(int column) => _columns.GetChild(column).GetChild<TextEdit>(1);

    /// <summary>The row the columns' carets are on: the difference moved to last.</summary>
    internal int Row => ColumnCount == 0 ? -1 : Text(0).GetCaretLine();

    public override void _Ready() {
      var content = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
      AddChild(content);
      var toolbar = new HBoxContainer();
      content.AddChild(toolbar);
      _sets = new OptionButton { TooltipText = "The frame dumps of one checksum error: the game instance, its runner and the frame." };
      _references = new OptionButton { TooltipText = "The client every other client's dump is compared with." };
      _previous = new Button { Text = "Previous difference", TooltipText = "Move to the previous row where a dump differs from the reference." };
      _next = new Button { Text = "Next difference", TooltipText = "Move to the next row where a dump differs from the reference." };
      _clear = new Button { Text = "Clear", TooltipText = "Drop every received frame dump." };
      _summary = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill, HorizontalAlignment = HorizontalAlignment.Right };
      toolbar.AddChild(_sets);
      toolbar.AddChild(_references);
      toolbar.AddChild(_previous);
      toolbar.AddChild(_next);
      toolbar.AddChild(_clear);
      toolbar.AddChild(_summary);
      _columns = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
      content.AddChild(_columns);

      // Signals of children, freed with them: C# events are fine here (DEC-082 is about connections we remove).
      _sets.ItemSelected += OnSetSelected;
      _references.ItemSelected += OnReferenceSelected;
      _previous.Pressed += OnPrevious;
      _next.Pressed += OnNext;
      _clear.Pressed += Clear;
      Refresh();
    }

    /// <summary>
    /// One dump from debugger session <paramref name="sessionId"/> (<see cref="QuantumStateProtocol.Dump"/> slots): kept
    /// unless malformed or a dump of the same client, runner and frame is already there (Unity keeps the first). The
    /// first dump of a new set selects that set and reveals the panel; a dump of the shown set shows again.
    /// </summary>
    internal void Receive(int sessionId, Godot.Collections.Array data) {
      if (!TryRead(data, out var runner, out var frame, out var actor, out var name, out var dump)) {
        return;
      }
      var set = (sessionId, runner, frame);
      var sets = Sets;
      for (var i = 0; i < DumpCount; ++i) {
        if (_dumpSessions[i] == sessionId && _dumpRunners[i] == runner && _dumpFrames[i] == frame && _dumpActors[i] == actor) {
          return;
        }
      }
      _dumpSessions = _dumpSessions.Append(sessionId).ToArray();
      _dumpRunners = _dumpRunners.Append(runner).ToArray();
      _dumpFrames = _dumpFrames.Append(frame).ToArray();
      _dumpActors = _dumpActors.Append(actor).ToArray();
      _dumpNames = _dumpNames.Append(name).ToArray();
      _dumps.Add(dump);
      var index = IndexOf(sets, set);
      if (index < 0) {
        _set = sets.Count;
        _referenceActor = -1;
        Refresh();
        if (IsInsideTree()) {
          MakeVisible();
        }
      } else if (index == _set) {
        Refresh();
      } else {
        UpdateToolbar();
      }
    }

    /// <summary>Drops every dump.</summary>
    internal void Clear() {
      _dumpSessions = Array.Empty<int>();
      _dumpRunners = Array.Empty<string>();
      _dumpFrames = Array.Empty<int>();
      _dumpActors = Array.Empty<int>();
      _dumpNames = Array.Empty<string>();
      _dumps = new();
      _set = -1;
      _referenceActor = -1;
      Refresh();
    }

    /// <summary>Shows set <paramref name="index"/> of <see cref="Sets"/>, compared with its first client.</summary>
    internal void SelectSet(int index) {
      if (index < 0 || index >= Sets.Count || index == _set) {
        return;
      }
      _set = index;
      _referenceActor = -1;
      Refresh();
    }

    /// <summary>Compares the shown set with the dump of <paramref name="actor"/>; nothing when the set has none.</summary>
    internal void SelectReference(int actor) {
      if (actor == _referenceActor || !ShownActors.Contains(actor)) {
        return;
      }
      _referenceActor = actor;
      Refresh();
    }

    /// <summary>Moves every column's caret to the next (<paramref name="direction"/> 1) or previous (-1) differing row; false when there is none.</summary>
    internal bool MoveToDifference(int direction) {
      var diff = EnsureDiff();
      var row = diff == null ? -1 : diff.NextDifference(Row, direction);
      if (row < 0) {
        return false;
      }
      MoveTo(row);
      return true;
    }

    /// <summary>
    /// Reads one dump message: every slot of its type, the dump compressed as it came, which must decompress. False for
    /// a malformed message, which is ignored.
    /// </summary>
    static bool TryRead(Godot.Collections.Array data, out string runner, out int frame, out int actor, out string name, out byte[] dump) {
      runner = name = null;
      dump = null;
      frame = actor = 0;
      if (data == null || data.Count != QuantumStateProtocol.DumpSlots
        || data[QuantumStateProtocol.DumpRunner].VariantType != Variant.Type.String
        || data[QuantumStateProtocol.DumpFrame].VariantType != Variant.Type.Int
        || data[QuantumStateProtocol.DumpActor].VariantType != Variant.Type.Int
        || data[QuantumStateProtocol.DumpActorName].VariantType != Variant.Type.String
        || data[QuantumStateProtocol.DumpText].VariantType != Variant.Type.PackedByteArray) {
        return false;
      }
      dump = data[QuantumStateProtocol.DumpText].AsByteArray();
      try {
        Compression.DecompressString(dump, Encoding.UTF8);
      } catch (Exception) {
        return false; // not Quantum's compressed text
      }
      runner = data[QuantumStateProtocol.DumpRunner].AsString();
      frame = data[QuantumStateProtocol.DumpFrame].AsInt32();
      actor = data[QuantumStateProtocol.DumpActor].AsInt32();
      name = data[QuantumStateProtocol.DumpActorName].AsString();
      return true;
    }

    static int IndexOf(IReadOnlyList<(int Session, string Runner, int Frame)> sets, (int Session, string Runner, int Frame) set) {
      for (var i = 0; i < sets.Count; ++i) {
        if (sets[i] == set) {
          return i;
        }
      }
      return -1;
    }

    /// <summary>The indices of the shown set's dumps, ordered by actor id.</summary>
    int[] Shown() {
      var sets = Sets;
      if (_set < 0 || _set >= sets.Count) {
        return Array.Empty<int>();
      }
      var (session, runner, frame) = sets[_set];
      return Enumerable.Range(0, DumpCount)
        .Where(i => _dumpSessions[i] == session && _dumpRunners[i] == runner && _dumpFrames[i] == frame)
        .OrderBy(i => _dumpActors[i])
        .ToArray();
    }

    QuantumFrameDiff EnsureDiff() {
      if (_diff != null) {
        return _diff;
      }
      var shown = Shown();
      if (shown.Length == 0) {
        return null;
      }
      _diff = new QuantumFrameDiff();
      _diff.Compute(shown.Select(i => Compression.DecompressString(_dumps[i], Encoding.UTF8)).ToArray(), Math.Max(0, Array.FindIndex(shown, i => _dumpActors[i] == _referenceActor)));
      return _diff;
    }

    /// <summary>Diffs the shown set again and rebuilds the columns, at the first difference.</summary>
    void Refresh() {
      _diff = null;
      if (_columns == null) {
        return;
      }
      foreach (var child in _columns.GetChildren()) {
        _columns.RemoveChild(child);
        child.QueueFree();
      }
      var shown = Shown();
      var diff = EnsureDiff();
      if (diff != null) {
        var font = GetThemeFont("source", "EditorFonts");
        var text = new StringBuilder();
        for (var column = 0; column < shown.Length; ++column) {
          var dump = shown[column];
          var name = string.IsNullOrEmpty(_dumpNames[dump]) ? "" : $" ({Escape(_dumpNames[dump])})";
          var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
          box.AddChild(new Label {
            Text = column == diff.Reference ? $"Client {_dumpActors[dump]}{name}: reference" : $"Client {_dumpActors[dump]}{name}: {diff.Diffs(column)} differing rows",
            ClipText = true,
          });
          text.Clear();
          for (var row = 0; row < diff.RowCount; ++row) {
            AppendEscaped(text.Append(row == 0 ? "" : "\n"), diff.Line(column, row));
          }
          var lines = new TextEdit {
            Text = text.ToString(),
            Editable = false,
            HighlightCurrentLine = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
          };
          if (font != null) {
            lines.AddThemeFontOverride("font", font);
          }
          for (var row = 0; row < diff.RowCount; ++row) {
            var kind = diff.Kind(column, row);
            if (kind != QuantumFrameDiffKind.Same) {
              lines.SetLineBackgroundColor(row, kind == QuantumFrameDiffKind.Modified ? ModifiedColor : kind == QuantumFrameDiffKind.Added ? AddedColor : RemovedColor);
            }
          }
          box.AddChild(lines);
          _columns.AddChild(box);
          lines.GetVScrollBar().ValueChanged += OnScrolled;
        }
        var first = diff.NextDifference(-1, 1);
        if (first >= 0) {
          MoveTo(first);
        }
      }
      UpdateToolbar();
    }

    void UpdateToolbar() {
      if (_sets == null) {
        return;
      }
      var sets = Sets;
      _sets.Clear();
      foreach (var (session, runner, frame) in sets) {
        _sets.AddItem(string.IsNullOrEmpty(runner) ? $"Instance {session + 1}, frame {frame}" : $"Instance {session + 1}, runner {runner}, frame {frame}");
      }
      if (sets.Count == 0) {
        _sets.AddItem("No frame dumps");
      }
      _sets.Select(Math.Max(0, _set));
      _sets.Disabled = sets.Count == 0;
      _references.Clear();
      var shown = Shown();
      var diff = EnsureDiff();
      foreach (var dump in shown) {
        _references.AddItem(string.IsNullOrEmpty(_dumpNames[dump]) ? $"Client {_dumpActors[dump]}" : $"Client {_dumpActors[dump]} ({Escape(_dumpNames[dump])})", _dumpActors[dump]);
      }
      _references.Disabled = _references.ItemCount == 0;
      if (_references.ItemCount > 0) {
        _references.Select(_references.GetItemIndex(_dumpActors[shown[diff.Reference]]));
      }
      var differing = diff == null ? 0 : Enumerable.Range(0, diff.RowCount).Count(diff.Differs);
      _summary.Text = diff == null ? NoDumpsText
        : $"{diff.Columns} {(diff.Columns == 1 ? "dump" : "dumps")}, {(differing == 0 ? "no differences" : $"{differing} differing rows")}";
      _previous.Disabled = _next.Disabled = differing == 0;
      _clear.Disabled = sets.Count == 0;
    }

    /// <summary><paramref name="text"/> as the panel shows it (<see cref="AppendEscaped"/>).</summary>
    internal static string Escape(string text) {
      return AppendEscaped(new StringBuilder(), text).ToString();
    }

    /// <summary>
    /// Appends <paramref name="text"/> as the panel shows it: every control character but tab, every format character
    /// (bidi overrides, zero-width characters) and every line or paragraph separator as a <c>\uXXXX</c> escape, and a
    /// backslash as <c>\\</c>, so the shown text maps back to the dump. Godot's controls would otherwise drop or hide
    /// them: a C# string handed to Godot ends at its first NUL (<c>docs/known-godot-issues/godot-dotnet-string-cut-at-nul.md</c>),
    /// and the others are invisible or reorder the line. A text with none of them is appended as it is; null appends
    /// nothing (an empty row).
    /// </summary>
    internal static StringBuilder AppendEscaped(StringBuilder builder, string text) {
      if (text == null) {
        return builder;
      }
      var start = 0;
      for (var i = 0; i < text.Length; ++i) {
        var c = text[i];
        if (c < ' ' ? c == '\t' : c != '\\' && (c < 0x7F || !IsInvisible(c))) {
          continue;
        }
        builder.Append(text, start, i - start);
        if (c == '\\') {
          builder.Append(@"\\");
        } else {
          builder.Append(@"\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
        }
        start = i + 1;
      }
      return builder.Append(text, start, text.Length - start);
    }

    static bool IsInvisible(char c) {
      switch (char.GetUnicodeCategory(c)) {
        case UnicodeCategory.Control:
        case UnicodeCategory.Format:
        case UnicodeCategory.LineSeparator:
        case UnicodeCategory.ParagraphSeparator:
          return true;
        default:
          return false;
      }
    }

    /// <summary>Puts every column's caret on <paramref name="row"/>, which scrolls it into view.</summary>
    void MoveTo(int row) {
      for (var column = 0; column < ColumnCount; ++column) {
        Text(column).SetCaretLine(row);
      }
    }

    void OnSetSelected(long index) {
      SelectSet((int)index);
    }

    void OnReferenceSelected(long index) {
      SelectReference(_references.GetItemId((int)index));
    }

    void OnPrevious() {
      MoveToDifference(-1);
    }

    void OnNext() {
      MoveToDifference(1);
    }

    /// <summary>One column scrolled: the others follow, so the same rows stay side by side.</summary>
    void OnScrolled(double value) {
      if (_scrolling) {
        return;
      }
      _scrolling = true;
      try {
        for (var column = 0; column < ColumnCount; ++column) {
          var lines = Text(column);
          if (lines.ScrollVertical != value) {
            lines.ScrollVertical = value;
          }
        }
      } finally {
        _scrolling = false;
      }
    }
  }
}
#endif
