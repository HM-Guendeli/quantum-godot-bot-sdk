#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;

  /// <summary>Questions about the shape of a behaviour tree, and the changes to it.</summary>
  public static class BotTree {
    /// <summary>Whether a node is part of the tree itself: the root, a composite, a leaf or a shared tree.</summary>
    public static bool IsTreeNode(BotNode node) => node is RootNode || IsChild(node);

    /// <summary>Whether a node can be the child of another.</summary>
    public static bool IsChild(BotNode node) => node is SharedTreeNode || HasInnerGraph(node);

    /// <summary>Whether a node has decorators and services, which are in the graph inside it.</summary>
    public static bool HasInnerGraph(BotNode node) => node is AssetNode { Asset: BTComposite or BTLeaf };

    /// <summary>The children in the order they run: from left to right.</summary>
    public static IEnumerable<BotNode> Children(BotDocument document, string id) {
      return document.Links.Where(l => l.From == id && l.FromSlot == BotSlots.Children).Select(l => document.FindNode(l.To)).Where(n => n != null).OrderBy(n => n.X);
    }

    /// <summary>The link from a node's parent, or null.</summary>
    public static BotLink ParentLink(BotDocument document, string id) {
      return document.Links.FirstOrDefault(l => l.To == id && l.FromSlot == BotSlots.Children);
    }

    /// <summary>The decorators or services of a node, in the order they run.</summary>
    public static List<BotNode> Chain(BotDocument document, string id, string slot) {
      var chain = new List<BotNode>();
      for (var next = Next(id, slot); next != null && !chain.Contains(next); next = Next(next.Id, BotSlots.Next)) {
        chain.Add(next);
      }
      return chain;

      BotNode Next(string from, string fromSlot) => document.Links.FirstOrDefault(l => l.From == from && l.FromSlot == fromSlot) is { } link ? document.FindNode(link.To) : null;
    }

    /// <summary>The place of each node in the order the tree is walked through, from 1. Nodes that never run have none.</summary>
    public static Dictionary<string, int> Order(BotDocument document) {
      var order = new Dictionary<string, int>();
      var muted = document.Links.Where(l => l.Muted && l.FromSlot == BotSlots.Children).Select(l => l.To).ToHashSet();
      var children = document.Links.Where(l => l.FromSlot == BotSlots.Children).ToLookup(l => l.From, l => l.To);
      var nodes = document.Nodes.Where(IsTreeNode).ToDictionary(n => n.Id);
      foreach (var root in nodes.Values.OfType<RootNode>().Take(1)) {
        Visit(root.Id);
      }
      return order;

      void Visit(string id) {
        foreach (var child in children[id].Where(c => !muted.Contains(c) && nodes.ContainsKey(c)).OrderBy(c => nodes[c].X)) {
          if (order.TryAdd(child, order.Count + 1)) {
            Visit(child);
          }
        }
      }
    }

    /// <summary>
    /// Gives a node another class. Fields of the same name and type keep their values, and links stay where they still fit.
    /// </summary>
    public static void Convert(BotDocument document, AssetNode node, AssetObject asset) {
      var old = node.Asset;
      var fields = SerializedFields.Of(old.GetType()).Where(BotObjects.IsEditable).ToDictionary(f => f.Name);
      var source = BotObjects.Copy(old);
      foreach (var field in SerializedFields.Of(asset.GetType()).Where(BotObjects.IsEditable)) {
        if (fields.TryGetValue(field.Name, out var same) && same.FieldType == field.FieldType) {
          field.SetValue(asset, same.GetValue(source));
        }
      }
      if (node.Name == old.GetType().Name) {
        node.Name = asset.GetType().Name;
      }
      node.Asset = asset;
      foreach (var link in document.Links.Where(l => l.From == node.Id || l.To == node.Id).ToList()) {
        if (link.From == node.Id && link.FromSlot is BotSlots.Decorators or BotSlots.Services) {
          continue;
        }
        var fits = link.From == node.Id ? BotSlotRules.Outputs(document, node).Contains(link.FromSlot) : BotSlotRules.Inputs(document, node).Contains(link.ToSlot);
        // The links from a state or transition go to the same slot as before.
        if (!fits || !BotSlotRules.CanConnect(document, link.From, link.FromSlot, link.To, link.ToSlot)) {
          document.Links.Remove(link);
        }
      }
    }

    /// <summary>The base classes whose subclasses can take the place of a node's class.</summary>
    public static Type[] Family(AssetObject asset) => asset switch {
      BTComposite or BTLeaf => new[] { typeof(BTComposite), typeof(BTLeaf) },
      BTDecorator => new[] { typeof(BTDecorator) },
      BTService => new[] { typeof(BTService) },
      AIAction => new[] { typeof(AIAction) },
      HFSMDecision => new[] { typeof(HFSMDecision) },
      AIFunction => new[] { typeof(AIFunction) },
      _ => Array.Empty<Type>(),
    };
  }
}
#endif
