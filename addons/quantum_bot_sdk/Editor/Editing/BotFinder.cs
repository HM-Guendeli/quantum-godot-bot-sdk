#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;

  /// <summary>Finds the nodes of a document, in all of its graphs.</summary>
  public static class BotFinder {
    /// <summary>All nodes as choices. The category is the path of the graph a node is in.</summary>
    /// <param name="nameOf">The name the editor shows for a node.</param>
    public static List<BotNodeChoice> All(BotDocument document, Func<BotNode, string> nameOf) {
      var paths = new Dictionary<string, string>();
      return document.Nodes.Select(n => new BotNodeChoice(nameOf(n), PathOf(n.Graph), $"{KindOf(n)}\nId: {n.Id}{(n.Guid != 0 ? $"\nAsset: {n.Guid}" : "")}", () => n))
        .OrderBy(c => c.Category, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();

      string PathOf(string graph) {
        if (!paths.TryGetValue(graph, out var path)) {
          var names = BotEdits.Path(document, graph).Skip(1).Select(g => nameOf(document.FindNode(BotEdits.Owner(g))).Replace('/', '∕') + g[BotEdits.Owner(g).Length..].Replace('/', ' '));
          paths[graph] = path = string.Join('/', names.Prepend("Root"));
        }
        return path;
      }
    }

    /// <summary>The nodes that fit a text by name or class, the best first; or the one with this id or asset GUID.</summary>
    public static List<BotNodeChoice> Search(IEnumerable<BotNodeChoice> nodes, string text) {
      text = text.Trim();
      var all = nodes.Select(c => (Choice: c, Node: c.Create())).ToList();
      var exact = all.Where(c => c.Node.Id.Equals(text, StringComparison.OrdinalIgnoreCase) || (c.Node.Guid != 0 && c.Node.Guid.ToString() == text)).Select(c => c.Choice).ToList();
      return exact.Count > 0 ? exact : all.Select(c => (c.Choice, Score: Math.Max(BotNodeChoice.Match(c.Choice.Name, text), BotNodeChoice.Match(KindOf(c.Node), text) - 1)))
        .Where(c => c.Score >= 0).OrderByDescending(c => c.Score).Select(c => c.Choice).ToList();
    }

    /// <summary>The class of a node's asset, or what else it is.</summary>
    public static string KindOf(BotNode node) => node switch {
      AssetNode asset => asset.Asset?.GetType().Name ?? asset.MissingClass ?? "",
      StateNode => "State",
      TransitionNode => "Transition",
      TransitionSetNode set => set.IsAny ? "ANY" : "Transition Set",
      PortalNode => "Portal",
      RootNode => "Root",
      SharedTreeNode => "Shared Tree",
      ConsiderationNode => "Consideration",
      _ => "Variable",
    };
  }
}
#endif
