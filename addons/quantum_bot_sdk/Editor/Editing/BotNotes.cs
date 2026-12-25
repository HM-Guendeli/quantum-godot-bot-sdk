#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System.Collections.Generic;
  using System.Linq;

  /// <summary>
  /// The comments of a document: frames around nodes, which can be inside each other, and sticky notes. Two frames never
  /// overlap only in part. Plain C#, without undo.
  /// </summary>
  public static class BotNotes {
    public static BotNote Find(BotDocument document, string id) => document.Notes.FirstOrDefault(n => n.Id == id);

    public static bool IsFrame(BotNote note) => note.Nodes.Length > 0;

    static IEnumerable<BotNote> Frames(BotDocument document, string graph) => document.Notes.Where(n => IsFrame(n) && n.Graph == graph);

    /// <summary>The innermost frame around a node, or null.</summary>
    public static BotNote FrameOf(BotDocument document, string graph, string node) {
      return Innermost(document, Frames(document, graph).Where(f => f.Nodes.Contains(node)));
    }

    /// <summary>The frame that another one is directly in, or null.</summary>
    public static BotNote ParentOf(BotDocument document, BotNote frame) {
      var index = document.Notes.IndexOf(frame);
      return Innermost(document, Frames(document, frame.Graph).Where(f => f != frame && !frame.Nodes.Except(f.Nodes).Any()
        && (f.Nodes.Length > frame.Nodes.Length || document.Notes.IndexOf(f) < index)));
    }

    // Of two frames around the same nodes, the later one is the inner one.
    static BotNote Innermost(BotDocument document, IEnumerable<BotNote> frames) {
      return frames.OrderBy(f => f.Nodes.Length).ThenByDescending(document.Notes.IndexOf).FirstOrDefault();
    }

    /// <summary>Puts a frame around nodes. It takes in the whole of a frame that it would cut through.</summary>
    public static BotNote AddFrame(BotDocument document, string graph, IEnumerable<string> nodes, string text) {
      var all = nodes.ToList();
      while (Frames(document, graph).FirstOrDefault(f => f.Nodes.Any(all.Contains) && f.Nodes.Except(all).Any() && all.Except(f.Nodes).Any()) is { } cut) {
        all.AddRange(cut.Nodes.Except(all).ToList());
      }
      var frame = new BotNote { Graph = graph, Nodes = all.ToArray(), Text = text };
      document.Notes.Add(frame);
      return frame;
    }

    public static BotNote AddSticky(BotDocument document, string graph, int x, int y, string text) {
      var note = new BotNote { Graph = graph, X = x, Y = y, Text = text };
      document.Notes.Add(note);
      return note;
    }

    /// <summary>Moves nodes into a frame, and so into the frames around it. They leave the frames they were in.</summary>
    public static void MoveInto(BotDocument document, string frame, IReadOnlyCollection<string> nodes) {
      var target = Find(document, frame);
      var around = new HashSet<BotNote>();
      for (var next = target; next != null && around.Add(next);) {
        next = ParentOf(document, next);
      }
      TakeOut(document, target.Graph, nodes, around);
      foreach (var note in around) {
        note.Nodes = note.Nodes.Union(nodes).ToArray();
      }
    }

    /// <summary>Takes nodes out of all frames. A frame without nodes goes.</summary>
    public static void TakeOut(BotDocument document, string graph, IReadOnlyCollection<string> nodes, IReadOnlySet<BotNote> except = null) {
      foreach (var frame in Frames(document, graph).Where(f => except?.Contains(f) != true).ToList()) {
        frame.Nodes = frame.Nodes.Except(nodes).ToArray();
        if (!IsFrame(frame)) {
          document.Notes.Remove(frame);
        }
      }
    }
  }
}
#endif
