#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;

  /// <summary>
  /// The changes the visual editor makes to a document beyond setting a value. Each one leaves the document without loose
  /// ends: no link, transition or list entry of something that is gone. Plain C#, without undo.
  /// </summary>
  public static class BotEdits {
    /// <summary>The nodes inside a node, at any depth: those of its graphs and of the graphs inside them.</summary>
    public static HashSet<string> Inside(BotDocument document, IEnumerable<string> ids) {
      var byOwner = document.Nodes.Where(n => n.Graph != BotGraphs.Root).ToLookup(n => Owner(n.Graph));
      var result = new HashSet<string>();
      var open = new Stack<string>(ids);
      while (open.TryPop(out var id)) {
        foreach (var node in byOwner[id].Where(n => result.Add(n.Id))) {
          open.Push(node.Id);
        }
      }
      return result;
    }

    /// <summary>The id of the node whose graph this is, or an empty string for the document's own graph.</summary>
    public static string Owner(string graph) => graph.Split('/')[0];

    /// <summary>The graphs from the document's own to <paramref name="graph"/>.</summary>
    public static List<string> Path(BotDocument document, string graph) {
      var path = new List<string>();
      while (graph != BotGraphs.Root && !path.Contains(graph) && document.FindNode(Owner(graph)) is { } owner) {
        path.Insert(0, graph);
        graph = owner.Graph;
      }
      path.Insert(0, BotGraphs.Root);
      return path;
    }

    /// <summary>The place of the fixed node of a graph, which stands for the graph's owner. Null when the graph has none.</summary>
    public static (int X, int Y)? Entry(BotNode owner, string graph) => owner switch {
      StateNode state => (state.EntryX, state.EntryY),
      TransitionNode transition => (transition.EntryX, transition.EntryY),
      AssetNode node => (node.EntryX, node.EntryY),
      ConsiderationNode node when graph.EndsWith(BotGraphs.Actions, StringComparison.Ordinal) => (node.ActionsX, node.ActionsY),
      ConsiderationNode node when graph.EndsWith(BotGraphs.Rank, StringComparison.Ordinal) => (node.RankX, node.RankY),
      ConsiderationNode node when graph.EndsWith(BotGraphs.Commitment, StringComparison.Ordinal) => (node.CommitmentX, node.CommitmentY),
      _ => null,
    };

    public static void SetEntry(BotNode owner, string graph, int x, int y) {
      switch (owner) {
        case StateNode state:
          (state.EntryX, state.EntryY) = (x, y);
          break;
        case TransitionNode transition:
          (transition.EntryX, transition.EntryY) = (x, y);
          break;
        case AssetNode node:
          (node.EntryX, node.EntryY) = (x, y);
          break;
        case ConsiderationNode node when graph.EndsWith(BotGraphs.Actions, StringComparison.Ordinal):
          (node.ActionsX, node.ActionsY) = (x, y);
          break;
        case ConsiderationNode node when graph.EndsWith(BotGraphs.Rank, StringComparison.Ordinal):
          (node.RankX, node.RankY) = (x, y);
          break;
        case ConsiderationNode node when graph.EndsWith(BotGraphs.Commitment, StringComparison.Ordinal):
          (node.CommitmentX, node.CommitmentY) = (x, y);
          break;
      }
    }

    /// <summary>The nodes an output leads to one after the other: actions, decorators or services in the order they run.</summary>
    public static List<BotNode> Chain(BotDocument document, string id, string slot) {
      var chain = new List<BotNode>();
      for (var next = Next(id, slot); next != null && !chain.Contains(next); next = Next(next.Id, BotSlots.Next)) {
        chain.Add(next);
      }
      return chain;

      BotNode Next(string from, string fromSlot) => document.Links.FirstOrDefault(l => l.From == from && l.FromSlot == fromSlot) is { } link ? document.FindNode(link.To) : null;
    }

    /// <summary>The node that feeds an input, or null.</summary>
    public static BotNode Source(BotDocument document, string id, string slot) {
      return document.Links.FirstOrDefault(l => l.To == id && l.ToSlot == slot) is { } link ? document.FindNode(link.From) : null;
    }

    /// <summary>Adds a node. The first state of a graph becomes its default state.</summary>
    public static T Add<T>(BotDocument document, T node, string graph, int x, int y) where T : BotNode {
      (node.Graph, node.X, node.Y) = (graph, x, y);
      if (node is StateNode state) {
        state.IsDefault = !States(document, graph).Any(s => s.IsDefault);
        state.Name = UniqueName(States(document, graph).Select(s => s.Name), state.Name);
      }
      document.Nodes.Add(node);
      return node;
    }

    public static IEnumerable<StateNode> States(BotDocument document, string graph) {
      return document.Nodes.OfType<StateNode>().Where(s => s.Graph == graph);
    }

    /// <summary><paramref name="name"/>, with a number behind it when it is taken.</summary>
    public static string UniqueName(IEnumerable<string> taken, string name) {
      var names = taken.ToHashSet();
      if (!names.Contains(name)) {
        return name;
      }
      var stem = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
      for (var i = 2;; ++i) {
        if (!names.Contains(stem + i)) {
          return stem + i;
        }
      }
    }

    /// <summary>
    /// Deletes nodes with everything inside them, their links and their transitions, and comments. The root of a tree stays. When a default state goes, the first
    /// state left in its graph takes its place.
    /// </summary>
    public static void Delete(BotDocument document, IEnumerable<string> ids) {
      var gone = ids.Where(id => document.FindNode(id) is not RootNode).ToHashSet();
      for (var count = -1; count != gone.Count;) {
        count = gone.Count;
        gone.UnionWith(Inside(document, gone));
        gone.UnionWith(document.Nodes.OfType<TransitionNode>().Where(t => gone.Contains(t.From) || gone.Contains(t.To)).Select(t => t.Id));
      }
      var graphs = document.Nodes.OfType<StateNode>().Where(s => s.IsDefault && gone.Contains(s.Id) && !gone.Contains(Owner(s.Graph))).Select(s => s.Graph).ToList();
      document.Nodes.RemoveAll(n => gone.Contains(n.Id));
      document.Links.RemoveAll(l => gone.Contains(l.From) || gone.Contains(l.To));
      foreach (var set in document.Nodes.OfType<TransitionSetNode>()) {
        set.States = set.States.Where(s => !gone.Contains(s)).ToArray();
      }
      foreach (var note in document.Notes.Where(n => n.Nodes.Any(gone.Contains)).ToList()) {
        note.Nodes = note.Nodes.Where(n => !gone.Contains(n)).ToArray();
        if (note.Nodes.Length == 0) {
          // It was a frame around the nodes. Without any it would turn into a sticky note.
          document.Notes.Remove(note);
        }
      }
      document.Notes.RemoveAll(n => gone.Contains(n.Id) || gone.Contains(Owner(n.Graph)));
      foreach (var graph in graphs) {
        if (States(document, graph).FirstOrDefault(s => !s.Muted) is { } next) {
          next.IsDefault = true;
        }
      }
    }

    /// <summary>Links two slots. A slot that takes one link loses the one it had.</summary>
    public static BotLink Connect(BotDocument document, string from, string fromSlot, string to, string toSlot) {
      var source = document.FindNode(from);
      var isSingle = source is RootNode || IsChain(fromSlot) && !(source is ConsiderationNode && fromSlot == BotSlots.Next);
      document.Links.RemoveAll(l => (l.To == to && l.ToSlot == toSlot) || (l.From == from && l.FromSlot == fromSlot && isSingle));
      var link = new BotLink { From = from, FromSlot = fromSlot, To = to, ToSlot = toSlot };
      document.Links.Add(link);
      return link;
    }

    /// <summary>Whether a slot starts or continues a chain, and so leads to one node only.</summary>
    static bool IsChain(string slot) {
      return slot is BotSlots.OnEnter or BotSlots.OnUpdate or BotSlots.OnExit or BotSlots.Next or BotSlots.Decorators or BotSlots.Services;
    }

    public static void Disconnect(BotDocument document, string from, string fromSlot, string to, string toSlot) {
      document.Links.RemoveAll(l => l.From == from && l.FromSlot == fromSlot && l.To == to && l.ToSlot == toSlot);
    }

    /// <summary>Adds a transition between two nodes of the same graph.</summary>
    public static TransitionNode AddTransition(BotDocument document, string from, string to) {
      return Add(document, new TransitionNode { Name = DefaultTransitionName, From = from, To = to }, document.FindNode(from).Graph, 0, 0);
    }

    /// <summary>The name of a transition nobody named. The editor shows its condition instead.</summary>
    public const string DefaultTransitionName = "Transition";

    public static void MakeDefault(BotDocument document, StateNode state) {
      foreach (var other in States(document, state.Graph)) {
        other.IsDefault = other == state;
      }
    }

    // ---- variables ----

    public static BotVariable AddVariable(BotDocument document, BotVariableScope scope, string name) {
      var variable = new BotVariable {
        Scope = scope,
        Name = UniqueName(document.Variables.Where(v => v.Scope == scope).Select(v => v.Name), name),
        Type = scope == BotVariableScope.Event ? AIConfig.EValueType.None : AIConfig.EValueType.Int,
        HasDefault = scope is BotVariableScope.Constant or BotVariableScope.Config,
      };
      document.Variables.Add(variable);
      return variable;
    }

    /// <summary>Deletes a variable with the nodes that stand for it, and takes the event away from the transitions that use it.</summary>
    public static void DeleteVariable(BotDocument document, string id) {
      document.Variables.RemoveAll(v => v.Id == id);
      Delete(document, document.Nodes.OfType<VariableNode>().Where(n => n.Variable == id).Select(n => n.Id).ToList());
      foreach (var transition in document.Nodes.OfType<TransitionNode>().Where(t => t.Event == id)) {
        transition.Event = "";
      }
    }

    // ---- copies ----

    /// <summary>
    /// A document with copies of nodes and sticky notes, everything inside them, the links and transitions between them, the
    /// frames around them and the variables they use. The ids are still the old ones.
    /// </summary>
    public static BotDocument Copy(BotDocument document, IEnumerable<string> ids) {
      var top = ids.Where(id => document.FindNode(id) is not RootNode).ToHashSet();
      top.UnionWith(document.Nodes.OfType<TransitionNode>().Where(t => top.Contains(t.From) && top.Contains(t.To)).Select(t => t.Id).ToList());
      var all = Inside(document, top);
      all.UnionWith(top);
      var copy = new BotDocument { Id = document.Id, Kind = document.Kind };
      copy.Nodes.AddRange(document.Nodes.Where(n => all.Contains(n.Id)).Select(Clone));
      foreach (var node in copy.Nodes.Where(n => top.Contains(n.Id))) {
        node.Graph = BotGraphs.Root;
      }
      copy.Links.AddRange(document.Links.Where(l => all.Contains(l.From) && all.Contains(l.To)).Select(Clone));
      copy.Notes.AddRange(document.Notes.Where(n => all.Contains(Owner(n.Graph)) || (BotNotes.IsFrame(n) ? n.Nodes.All(all.Contains) : top.Contains(n.Id))).Select(Clone));
      foreach (var note in copy.Notes.Where(n => !all.Contains(Owner(n.Graph)))) {
        note.Graph = BotGraphs.Root;
      }
      var used = copy.Nodes.Select(n => n is VariableNode v ? v.Variable : (n as TransitionNode)?.Event).ToHashSet();
      copy.Variables.AddRange(document.Variables.Where(v => used.Contains(v.Id)).Select(Clone));
      return copy;
    }

    /// <summary>
    /// Adds what <see cref="Copy"/> took to a graph, under new ids. In another document, a variable of the same name and
    /// scope is used when there is one. Returns the ids of the new nodes and sticky notes in <paramref name="graph"/>.
    /// </summary>
    public static List<string> Paste(BotDocument document, BotDocument source, string graph, int dx, int dy) {
      // A copy of the copy: it can be pasted again.
      var copy = Copy(source, source.Nodes.Where(n => n.Graph == BotGraphs.Root).Select(n => n.Id).Concat(source.Notes.Where(n => n.Graph == BotGraphs.Root).Select(n => n.Id)));
      var ids = copy.Nodes.ToDictionary(n => n.Id, _ => BotDocument.NewId());
      string New(string id) => id != null && ids.TryGetValue(id, out var renewed) ? renewed : id;
      string NewGraph(string old) => old == BotGraphs.Root ? graph : New(Owner(old)) + old[Owner(old).Length..];

      foreach (var variable in copy.Variables.Where(v => document.FindVariable(v.Id) == null)) {
        if (document.Variables.FirstOrDefault(v => v.Scope == variable.Scope && v.Name == variable.Name) is { } same) {
          ids[variable.Id] = same.Id;
        } else {
          document.Variables.Add(variable);
        }
      }
      var pasted = new List<string>();
      foreach (var node in copy.Nodes) {
        var isTop = node.Graph == BotGraphs.Root;
        (node.Id, node.Graph, node.Guid) = (New(node.Id), NewGraph(node.Graph), 0);
        switch (node) {
          case TransitionNode transition:
            (transition.From, transition.To, transition.Event) = (New(transition.From), New(transition.To), New(transition.Event));
            break;
          case TransitionSetNode set:
            set.States = set.States.Select(New).Where(s => ids.ContainsValue(s) || document.FindNode(s)?.Graph == node.Graph).ToArray();
            break;
          case PortalNode portal:
            portal.Target = New(portal.Target);
            break;
          case VariableNode variable:
            variable.Variable = New(variable.Variable);
            break;
        }
        if (!isTop) {
          document.Nodes.Add(node);
          continue;
        }
        Add(document, node, graph, node.X + dx, node.Y + dy);
        pasted.Add(node.Id);
      }
      foreach (var link in copy.Links) {
        (link.Id, link.From, link.To) = (BotDocument.NewId(), New(link.From), New(link.To));
        document.Links.Add(link);
      }
      foreach (var note in copy.Notes) {
        var isTop = note.Graph == BotGraphs.Root && !BotNotes.IsFrame(note);
        (note.Id, note.Graph, note.Nodes) = (BotDocument.NewId(), NewGraph(note.Graph), note.Nodes.Select(New).ToArray());
        document.Notes.Add(note);
        if (isTop) {
          (note.X, note.Y) = (note.X + dx, note.Y + dy);
          pasted.Add(note.Id);
        }
      }
      return pasted;
    }

    static T Clone<T>(T item) where T : BotItem {
      var clone = (T)BotObjects.CopyItem(item);
      clone.Id = item.Id;
      if (item is AssetNode source && clone is AssetNode target) {
        target.Asset = source.Asset == null ? null : BotObjects.Copy(source.Asset);
        target.MissingClass = source.MissingClass;
      }
      return clone;
    }
  }
}
#endif
