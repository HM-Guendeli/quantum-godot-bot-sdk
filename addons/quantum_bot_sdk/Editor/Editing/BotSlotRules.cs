#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using System.Reflection;

  /// <summary>What a slot carries. Only slots of the same kind can be linked.</summary>
  public enum BotSlotKind {
    /// <summary>A transition.</summary>
    Flow,
    /// <summary>A chain of actions.</summary>
    Actions,
    Decision,
    Value,
    /// <summary>A parent and its child in a behaviour tree.</summary>
    Tree,
    /// <summary>A chain of decorators.</summary>
    Decorators,
    /// <summary>A chain of services.</summary>
    Services,
    /// <summary>A consideration and one nested in it.</summary>
    Consideration,
  }

  /// <summary>Which links the compiler takes, for the editor to refuse the others while they are drawn.</summary>
  public static class BotSlotRules {
    /// <summary>The fields of a node's class that the editor shows, in the order of the class.</summary>
    public static IEnumerable<FieldInfo> Fields(AssetObject asset) => SerializedFields.Of(asset.GetType()).Where(BotObjects.IsEditable);

    /// <summary>Whether a link can feed a field: not a list or a nested object.</summary>
    public static bool IsLinkable(FieldInfo field) {
      var type = field.FieldType;
      return IsKey(field) || BotObjects.ParamValueType(type) != null || BotObjects.IsAssetRef(type) || type.IsPrimitive || type.IsEnum
        || type == typeof(string) || type == typeof(EntityRef) || type.Namespace == typeof(Photon.Deterministic.FP).Namespace;
    }

    public static bool IsKey(FieldInfo field) => field.FieldType == typeof(AIBlackboardValueKey);

    public static BotSlotKind KindOf(BotNode node, string slot) => slot switch {
      BotSlots.OnEnter or BotSlots.OnUpdate or BotSlots.OnExit => BotSlotKind.Actions,
      BotSlots.Children => BotSlotKind.Tree,
      BotSlots.Decorators => BotSlotKind.Decorators,
      BotSlots.Services => BotSlotKind.Services,
      BotSlots.In or BotSlots.Next => node switch {
        AssetNode { Asset: BTDecorator } => BotSlotKind.Decorators,
        AssetNode { Asset: BTService } => BotSlotKind.Services,
        AssetNode { Asset: BTNode } or SharedTreeNode => BotSlotKind.Tree,
        AssetNode => BotSlotKind.Actions,
        ConsiderationNode => BotSlotKind.Consideration,
        _ => BotSlotKind.Flow,
      },
      BotSlots.Decision => BotSlotKind.Decision,
      BotSlots.Result => node is AssetNode { Asset: HFSMDecision } ? BotSlotKind.Decision : BotSlotKind.Value,
      _ => slot.StartsWith(BotSlots.DecisionsPrefix, StringComparison.Ordinal) ? BotSlotKind.Decision : BotSlotKind.Value,
    };

    /// <summary>Whether a link would be valid. It must not lead back to where it starts.</summary>
    public static bool CanConnect(BotDocument document, string from, string fromSlot, string to, string toSlot) {
      var (source, target) = (document.FindNode(from), document.FindNode(to));
      if (source == null || target == null || from == to || KindOf(source, fromSlot) != KindOf(target, toSlot) || Reaches(document, to, from)) {
        return false;
      }
      if (KindOf(source, fromSlot) != BotSlotKind.Value) {
        return true;
      }
      if (target is ConsiderationNode) {
        // Only a function that gives the right type, and no constant or other variable.
        var result = source is AssetNode { Asset: AIFunction function } ? BotObjects.FunctionResultType(function.GetType()) : null;
        return result != null && result == (toSlot == BotSlots.Rank ? typeof(int) : toSlot == BotSlots.Commitment ? typeof(bool) : null);
      }
      var field = target is AssetNode { Asset: { } asset } ? Fields(asset).FirstOrDefault(f => f.Name == toSlot) : null;
      return field != null && CanFeed(document, source, fromSlot, field);
    }

    /// <summary>Whether a node makes sense in a graph of a document.</summary>
    public static bool BelongsIn(BotDocument document, string graph, BotNode node) {
      var owner = document.FindNode(BotEdits.Owner(graph));
      if (document.Kind == BotDocumentKind.BT) {
        return node switch {
          AssetNode { Asset: BTDecorator or BTService } => owner != null,
          AssetNode { Asset: BTNode } or SharedTreeNode => owner == null,
          VariableNode or AssetNode { Asset: AIFunction or null } => true,
          _ => false,
        };
      }
      if (document.Kind == BotDocumentKind.UT) {
        return node switch {
          ConsiderationNode => owner == null,
          AssetNode { Asset: AIAction } => graph.EndsWith(BotGraphs.Actions, StringComparison.Ordinal),
          AssetNode { Asset: ResponseCurve } => graph.EndsWith(BotGraphs.Curves, StringComparison.Ordinal),
          VariableNode or AssetNode { Asset: AIFunction or null } => owner != null,
          _ => false,
        };
      }
      return node switch {
        StateNode or TransitionNode or TransitionSetNode or PortalNode => owner is not TransitionNode,
        AssetNode { Asset: AIAction } => owner is StateNode,
        AssetNode { Asset: HFSMDecision } => owner is TransitionNode,
        VariableNode or AssetNode { Asset: AIFunction or null } => owner != null,
        _ => false,
      };
    }

    /// <summary>Whether a transition can lead to a node.</summary>
    public static bool CanEnter(BotNode node) => node is StateNode or PortalNode or TransitionSetNode { IsAny: false };

    /// <summary>
    /// The first slot of a node that is not in the document yet to which a slot of another node could be linked, or null.
    /// </summary>
    public static string FindSlot(BotDocument document, BotNode added, string other, string otherSlot, bool otherIsOutput) {
      if (document.FindNode(other) is not { } node) {
        return null;
      }
      if (KindOf(node, otherSlot) == BotSlotKind.Flow) {
        return (otherIsOutput ? CanEnter(added) : added is StateNode or TransitionSetNode) ? BotSlots.In : null;
      }
      document.Nodes.Add(added);
      try {
        return otherIsOutput ? Inputs(document, added).FirstOrDefault(s => CanConnect(document, other, otherSlot, added.Id, s))
          : Outputs(document, added).FirstOrDefault(s => CanConnect(document, added.Id, s, other, otherSlot));
      } finally {
        document.Nodes.Remove(added);
      }
    }

    static bool CanFeed(BotDocument document, BotNode source, string slot, FieldInfo field) {
      var parameter = BotObjects.ParamValueType(field.FieldType);
      if (source is VariableNode node) {
        if (document.FindVariable(node.Variable) is not { } variable) {
          return false;
        }
        if (slot == BotSlots.Key || IsKey(field)) {
          return slot == BotSlots.Key && IsKey(field) && variable.Scope == BotVariableScope.Blackboard;
        }
        var value = variable.Scope == BotVariableScope.Event ? variable.Name : BotObjects.ValueOf(variable.Type, variable.Default);
        return IsLinkable(field) && BotObjects.TryConvert(value, parameter ?? field.FieldType, out _);
      }
      if (source is not AssetNode { Asset: AIFunction function }) {
        return false;
      }
      if (BotObjects.IsAssetRef(field.FieldType)) {
        return field.FieldType.IsGenericType && field.FieldType.GetGenericArguments()[0].IsInstanceOfType(function);
      }
      return parameter != null && field.FieldType.GetField(nameof(AIParamInt.FunctionRef)) != null
        && parameter == BotObjects.FunctionResultType(function.GetType());
    }

    /// <summary>Whether links lead from one node to another.</summary>
    static bool Reaches(BotDocument document, string from, string to) {
      var targets = document.Links.ToLookup(l => l.From, l => l.To);
      var visited = new HashSet<string>();
      var open = new Stack<string>(new[] { from });
      while (open.TryPop(out var id)) {
        if (id == to) {
          return true;
        }
        if (visited.Add(id)) {
          foreach (var next in targets[id]) {
            open.Push(next);
          }
        }
      }
      return false;
    }

    /// <summary>The slots a new link from or to a node of this kind could use, in the order they are shown.</summary>
    public static IEnumerable<string> Outputs(BotDocument document, BotNode node) {
      switch (node) {
        case VariableNode variable:
          if (document.FindVariable(variable.Variable)?.Scope == BotVariableScope.Blackboard) {
            yield return BotSlots.Key;
          }
          yield return BotSlots.Value;
          break;
        case RootNode or AssetNode { Asset: BTComposite }:
          yield return BotSlots.Children;
          break;
        case AssetNode { Asset: AIAction or BTDecorator or BTService }:
          yield return BotSlots.Next;
          break;
        case ConsiderationNode:
          yield return BotSlots.Next;
          break;
        case AssetNode { Asset: ResponseCurve }:
          // The consideration around it takes all of its curves.
          break;
        case AssetNode { Asset: HFSMDecision or AIFunction }:
          yield return BotSlots.Result;
          break;
      }
    }

    public static IEnumerable<string> Inputs(BotDocument document, BotNode node) {
      if (node is SharedTreeNode or ConsiderationNode) {
        yield return BotSlots.In;
      }
      if (node is not AssetNode { Asset: { } asset }) {
        yield break;
      }
      if (asset is AIAction or BTNode or BTService) {
        yield return BotSlots.In;
      }
      if (asset is HFSMLogicalDecision) {
        for (var i = 0; i < OperandSlots(document, node.Id, asset); ++i) {
          yield return BotSlots.DecisionsPrefix + i;
        }
      }
      foreach (var field in Fields(asset).Where(IsLinkable)) {
        yield return field.Name;
      }
    }

    /// <summary>The operands a logical decision shows: the linked ones and a free one.</summary>
    public static int OperandSlots(BotDocument document, string id, AssetObject asset) {
      if (asset is HFSMNotDecision) {
        return 1;
      }
      var last = document.Links.Where(l => l.To == id && l.ToSlot.StartsWith(BotSlots.DecisionsPrefix, StringComparison.Ordinal))
        .Select(l => int.TryParse(l.ToSlot.AsSpan(BotSlots.DecisionsPrefix.Length), out var index) ? index : 0).DefaultIfEmpty(-1).Max();
      return Math.Max(2, last + 2);
    }
  }
}
#endif
