#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System.Collections.Generic;
  using System.Linq;
  using Godot;

  /// <summary>
  /// Comments on the canvas: a <see cref="GraphFrame"/> around nodes, which moves them along, and a plain node for a sticky
  /// note. Their names are the ids of the notes.
  /// </summary>
  public partial class BotCanvas {
    /// <summary>The width of a sticky note, and the space between a frame and its nodes.</summary>
    const float StickyWidth = 220;
    const int FrameMargin = 24;

    BotNote FindNote(string id) => Document == null ? null : BotNotes.Find(Document, id);

    IEnumerable<GraphElement> NoteElements => GetChildren().OfType<GraphElement>().Where(e => e is not BotGraphNode);

    void SetupNotes() {
      GraphElementsLinkedToFrameRequest += (elements, frame) => {
        var nodes = elements.Select(e => e.AsString()).Where(id => FindGraphNode(id) != null).ToList();
        if (nodes.Count > 0) {
          _editor.Edit("Move into comment", d => BotNotes.MoveInto(d, frame, nodes));
        }
      };
    }

    void AddNotes(HashSet<string> selected) {
      var notes = Document.Notes.Where(n => n.Graph == _editor.Graph).ToList();
      // The outer frames first: they are drawn below the inner ones.
      foreach (var frame in notes.Where(BotNotes.IsFrame).OrderByDescending(n => n.Nodes.Length)) {
        Add(new GraphFrame { AutoshrinkEnabled = true, AutoshrinkMargin = (int)(FrameMargin * _scale), TintColorEnabled = true, TintColor = BotStyle.Comment }, frame);
      }
      foreach (var sticky in notes.Where(n => !BotNotes.IsFrame(n))) {
        var node = new GraphNode { Title = "Note", PositionOffset = new Vector2(sticky.X, sticky.Y) * _scale };
        Add(node, sticky);
        BotStyle.SetTitleColor(node, BotStyle.Sticky);
        node.AddChild(new Label { Text = sticky.Text, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(StickyWidth * _scale, 0) });
      }
      foreach (var frame in notes.Where(BotNotes.IsFrame)) {
        foreach (var node in frame.Nodes.Where(n => FindGraphNode(n) != null && BotNotes.FrameOf(Document, _editor.Graph, n) == frame)) {
          AttachGraphElementToFrame(node, frame.Id);
        }
        if (BotNotes.ParentOf(Document, frame) is { } parent) {
          AttachGraphElementToFrame(frame.Id, parent.Id);
        }
      }

      void Add(GraphElement element, BotNote note) {
        element.Name = note.Id;
        AddChild(element);
        if (element is GraphFrame frame) {
          frame.Draw += () => DrawText(frame, note.Text);
        }
        element.Selected = selected.Contains(note.Id);
        element.GuiInput += input => OnNoteInput(element, input);
      }
    }

    /// <summary>Writes a comment above its frame: Godot's title of a frame has one line only.</summary>
    static void DrawText(GraphFrame frame, string text) {
      var (font, size) = (frame.GetThemeFont("font", "Label"), frame.GetThemeFontSize("font_size", "Label"));
      var height = font.GetMultilineStringSize(text, HorizontalAlignment.Left, frame.Size.X, size).Y;
      frame.DrawMultilineString(font, new Vector2(0, font.GetAscent(size) - height - size / 3f), text, HorizontalAlignment.Left, frame.Size.X, size, modulate: BotStyle.CommentText);
    }

    void OnNoteInput(GraphElement element, InputEvent input) {
      if (input is not InputEventMouseButton { Pressed: true } mouse) {
        return;
      }
      if (mouse.ButtonIndex == MouseButton.Left && mouse.DoubleClick) {
        element.AcceptEvent();
        Run(Command.EditText, element.Name);
      } else if (mouse.ButtonIndex == MouseButton.Right) {
        element.AcceptEvent();
        if (!element.Selected) {
          SetSelected(element);
        }
        _menu.Clear();
        _menu.AddItem("Edit Text...", (int)Command.EditText);
        _menu.AddItem("Delete Comment", (int)Command.Delete);
        OpenMenu(element.Name);
      }
    }

    /// <summary>Asks for a text, and puts a frame with it around the selected nodes, or a sticky note in an empty place.</summary>
    public void AddComment(Vector2 position) {
      if (Document == null) {
        return;
      }
      var (graph, at) = (_editor.Graph, ToDocument(position));
      var nodes = GraphNodes.Where(n => n.Selected).Select(n => n.Name.ToString()).ToList();
      _editor.AskText("", text => {
        BotNote added = null;
        _editor.Edit("Add comment", d => added = nodes.Count > 0 ? BotNotes.AddFrame(d, graph, nodes, text) : BotNotes.AddSticky(d, graph, at.X, at.Y, text));
        _editor.SelectWhenReady(added.Id);
      });
    }

    /// <summary>What a command for the selection is about: the selected nodes and sticky notes, and the nodes in selected frames.</summary>
    List<string> SelectedItems() {
      var notes = NoteElements.Where(e => e.Selected).Select(e => FindNote(e.Name)).Where(n => n != null).ToList();
      return SelectedNodes().Concat(notes.SelectMany(n => BotNotes.IsFrame(n) ? n.Nodes.Where(i => i != _editor.GraphOwner?.Id) : new[] { n.Id })).Distinct().ToList();
    }

    void RunForNote(Command command, BotNote note) {
      var id = note.Id;
      if (command is Command.EditText or Command.Rename or Command.Open) {
        _editor.AskText(note.Text, text => _editor.Edit("Edit comment", d => BotNotes.Find(d, id).Text = text));
      } else if (command == Command.Delete) {
        DeleteItems(NoteElements.Where(e => e.Selected).Select(e => e.Name.ToString()).Append(id));
      }
    }
  }
}
#endif
