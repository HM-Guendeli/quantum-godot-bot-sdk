#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;

  /// <summary>
  /// What a running agent does, by the nodes of the open document: the agent's own one, or a shared tree that is part of it.
  /// </summary>
  public sealed class BotLive {
    readonly Dictionary<string, BotDebugNode> _nodes = new();
    readonly Dictionary<string, BotDebugCurve> _curves = new();
    readonly Dictionary<string, string> _blackboard = new();
    readonly IReadOnlyList<string> _transitions;

    /// <param name="agent">The document that the agent runs.</param>
    /// <param name="open">The document in the graph editor.</param>
    /// <param name="find">Finds a document by its id, or returns null.</param>
    public BotLive(BotDebugState state, BotDocument agent, BotDocument open, Func<string, BotDocument> find) {
      _transitions = state.Transitions;
      var byId = state.Nodes.GroupBy(n => n.Id).ToDictionary(g => g.Key, g => g.First());
      if (agent?.Id == open.Id) {
        Take(open, byId, "", find);
      } else if (UseOf(open, byId) is { } suffix) {
        Take(open, byId, suffix, find);
      } else {
        _transitions = Array.Empty<string>();
        return;
      }
      foreach (var (name, value) in state.Blackboard) {
        _blackboard[name] = value;
      }
    }

    /// <summary>What happens at a node, or null.</summary>
    public BotDebugNode Of(string id) => _nodes.GetValueOrDefault(id);

    /// <summary>What a response curve got and gave, or null when it was not looked at.</summary>
    public BotDebugCurve? CurveOf(string id) => _curves.TryGetValue(id, out var curve) ? curve : null;

    /// <summary>The value of a blackboard entry, or null.</summary>
    public string ValueOf(string blackboardEntry) => _blackboard.GetValueOrDefault(blackboardEntry);

    /// <summary>The place of a transition among the last ones: 0 for the latest, -1 when it is not one of them.</summary>
    public int AgeOf(string transition) {
      for (var i = 0; i < _transitions.Count; ++i) {
        if (_transitions[i] == transition) {
          return i;
        }
      }
      return -1;
    }

    /// <summary>
    /// What follows a node's id in the circuit ids of a shared tree, or null when the agent does nothing in it. A tree may be
    /// used in several places: the one that runs counts.
    /// </summary>
    static string UseOf(BotDocument open, Dictionary<string, BotDebugNode> nodes) {
      return nodes.Values.Where(n => n.Id.Contains('/') && open.FindNode(n.Id.Split('/')[0]) != null)
        .OrderByDescending(n => n.Status == BotDebugStatus.Active).Select(n => n.Id[n.Id.IndexOf('/')..]).FirstOrDefault();
    }

    void Take(BotDocument document, Dictionary<string, BotDebugNode> nodes, string suffix, Func<string, BotDocument> find) {
      foreach (var item in document.Nodes) {
        if (BotTree.IsChild(item)) {
          var status = StatusOf(document, item, nodes, suffix, find, 0);
          if (status != BotDebugStatus.None) {
            _nodes[item.Id] = new BotDebugNode { Id = item.Id, Status = status };
          }
        } else if (nodes.TryGetValue(item.Id + suffix, out var node)) {
          _nodes[item.Id] = node;
        }
      }
      if (document.Kind == BotDocumentKind.HFSM) {
        // A state is active together with those around it.
        foreach (var active in _nodes.Values.ToList()) {
          foreach (var graph in BotEdits.Path(document, document.FindNode(active.Id).Graph).Skip(1)) {
            _nodes[BotEdits.Owner(graph)] = new BotDebugNode { Id = BotEdits.Owner(graph), Status = active.Status };
          }
        }
      }
      foreach (var consideration in document.Nodes.OfType<ConsiderationNode>()) {
        if (_nodes.TryGetValue(consideration.Id, out var node)) {
          foreach (var (curve, result) in CurvesOf(document, consideration.Id).Zip(node.Curves)) {
            _curves[curve.Id] = result;
          }
        }
      }
    }

    /// <summary>The response curves of a consideration that count, in the order they are looked at.</summary>
    public static IEnumerable<AssetNode> CurvesOf(BotDocument document, string consideration) {
      return document.Nodes.OfType<AssetNode>().Where(n => n.Graph == consideration + BotGraphs.Curves && n.Asset is ResponseCurve && !n.Muted);
    }

    /// <summary>
    /// The status of a composite, leaf or shared tree. When a decorator stops a node, the node itself never hears of it, but to
    /// the tree it has failed.
    /// </summary>
    static BotDebugStatus StatusOf(BotDocument document, BotNode node, Dictionary<string, BotDebugNode> nodes, string suffix, Func<string, BotDocument> find, int depth) {
      if (node is SharedTreeNode shared) {
        // Its status is that of the first node in its document. The depth guards against trees that contain each other.
        return depth < 16 && find(shared.Document) is { } inner && inner.Nodes.OfType<RootNode>().FirstOrDefault() is { } root && BotTree.Children(inner, root.Id).FirstOrDefault() is { } top
          ? StatusOf(inner, top, nodes, $"/{node.Id}{suffix}", find, depth + 1) : BotDebugStatus.None;
      }
      if (nodes.TryGetValue(node.Id + suffix, out var own) && own.Status != BotDebugStatus.None) {
        return own.Status;
      }
      return BotEdits.Chain(document, node.Id, BotSlots.Decorators).Any(d => nodes.TryGetValue(d.Id + suffix, out var decorator) && decorator.Status == BotDebugStatus.Failure)
        ? BotDebugStatus.Failure : BotDebugStatus.None;
    }
  }
}
#endif
