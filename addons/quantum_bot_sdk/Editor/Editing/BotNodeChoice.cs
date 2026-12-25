#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using System.Reflection;

  /// <summary>An entry of the "add node" list.</summary>
  public sealed record BotNodeChoice(string Name, string Category, string Tooltip, Func<BotNode> Create) {
    static readonly Lazy<QuantumTypeTable> Types = new(() => new QuantumTypeTable());

    /// <summary>What can be added to a graph of a document.</summary>
    public static List<BotNodeChoice> For(BotDocument document, string graph) {
      var choices = new List<BotNodeChoice>();
      var owner = document.FindNode(BotEdits.Owner(graph));
      var isTree = document.Kind == BotDocumentKind.BT;
      var isUtility = document.Kind == BotDocumentKind.UT;
      if (isUtility && owner == null) {
        choices.Add(new("Consideration", "Considerations", "Something the agent can decide for. The one with the best score runs.",
          () => new ConsiderationNode { Name = "NewConsideration" }));
      } else if (isUtility && graph.EndsWith(BotGraphs.Actions, StringComparison.Ordinal)) {
        choices.AddRange(Classes<AIAction>("Actions"));
      } else if (isUtility && graph.EndsWith(BotGraphs.Curves, StringComparison.Ordinal)) {
        choices.Add(new("Response Curve", "Curves", "Turns an input into a score from 0 to 1. The scores of all curves are multiplied.",
          () => new AssetNode { Name = nameof(ResponseCurve), Asset = NewCurve() }));
      } else if (isUtility) {
        // Rank and commitment only take functions.
      } else if (isTree && owner == null) {
        choices.AddRange(Classes<BTComposite>("Composites"));
        choices.AddRange(Classes<BTLeaf>("Leaves"));
        choices.Add(new("Shared Tree", "Composites", "Runs the tree of another document in this place.", () => new SharedTreeNode { Name = "SharedTree" }));
      } else if (isTree) {
        choices.AddRange(Classes<BTDecorator>("Decorators"));
        choices.AddRange(Classes<BTService>("Services"));
      } else if (owner is not TransitionNode) {
        choices.Add(new("State", "States", "A state. A state inside another one runs together with it.", () => new StateNode { Name = "NewState" }));
        choices.Add(new("Transition Set", "States", "Transitions that several states share: lead a transition of each state here.",
          () => new TransitionSetNode { Name = "TransitionSet" }));
        choices.Add(new("ANY", "States", "Its transitions are added to all states of this graph, or to those you pick.",
          () => new TransitionSetNode { Name = "ANY", IsAny = true }));
        choices.Add(new("Portal", "States", "Leads transitions to a state of another graph.", () => new PortalNode { Name = "Portal" }));
      }
      if (owner is StateNode) {
        choices.AddRange(Classes<AIAction>("Actions"));
      }
      if (owner is TransitionNode) {
        choices.AddRange(Classes<HFSMDecision>("Decisions"));
      }
      if (isTree || owner != null) {
        choices.AddRange(Classes<AIFunction>("Functions"));
        choices.AddRange(document.Variables.Where(v => document.Kind == BotDocumentKind.HFSM || v.Scope != BotVariableScope.Event).OrderBy(v => v.Scope).ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
          .Select(v => new BotNodeChoice(v.Name, v.Scope.ToString(), "", () => new VariableNode { Name = v.Name, Variable = v.Id })));
      }
      return choices;
    }

    /// <summary>The classes that a node can be converted to.</summary>
    public static List<BotNodeChoice> Conversions(AssetObject asset) {
      return BotTree.Family(asset).SelectMany(f => Classes(f, "Convert to")).Where(c => c.Name != asset.GetType().Name).ToList();
    }

    static IEnumerable<BotNodeChoice> Classes<T>(string category) where T : BotSDKAsset => Classes(typeof(T), category);

    static IEnumerable<BotNodeChoice> Classes(Type type, string category) {
      return Types.Value.GetConcreteTypes(type)
        .Where(t => t != typeof(AIFunction) && t != typeof(BTRoot) && !t.IsDefined(typeof(BotSDKHiddenAttribute), false))
        .Select(t => new BotNodeChoice(t.Name, t.GetCustomAttribute<BotSDKCategoryAttribute>()?.Name is { Length: > 0 } own ? $"{category}/{own}" : category,
          t.GetCustomAttribute<BotSDKTooltipAttribute>()?.Text ?? "", () => new AssetNode { Name = t.Name, Asset = NewAsset(t) }))
        .OrderBy(c => c.Category, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase);
    }

    static ResponseCurve NewCurve() {
      var curve = (ResponseCurve)NewAsset(typeof(ResponseCurve));
      curve.Curve = BotCurves.Create(new[] { new BotCurveKey(0, 0, 1, 1), new BotCurveKey(1, 1, 1, 1) }, BotCurves.ClampForever, BotCurves.ClampForever);
      return curve;
    }

    /// <summary>A new object of a node's class. Its parameters exist, so that their values can be set.</summary>
    static AssetObject NewAsset(Type type) {
      var asset = AssetObject.Create(type);
      foreach (var field in BotSlotRules.Fields(asset).Where(f => f.GetValue(asset) == null && f.FieldType.GetConstructor(Type.EmptyTypes) != null)) {
        field.SetValue(asset, Activator.CreateInstance(field.FieldType));
      }
      return asset;
    }

    /// <summary>
    /// How well a search text fits, or -1: the letters must appear in order. Whole words and starts of words are better.
    /// </summary>
    public static int Match(string text, string search) {
      if (search.Length == 0) {
        return 0;
      }
      var at = text.IndexOf(search, StringComparison.OrdinalIgnoreCase);
      if (at >= 0) {
        return 1000 - text.Length + (at == 0 ? 500 : char.IsUpper(text[at]) || text[at - 1] is ' ' or '_' ? 250 : 0);
      }
      var (score, from) = (500 - text.Length, 0);
      foreach (var letter in search.Where(c => c != ' ')) {
        var next = text.IndexOf(letter.ToString(), from, StringComparison.OrdinalIgnoreCase);
        if (next < 0) {
          return -1;
        }
        score -= next - from;
        from = next + 1;
      }
      return Math.Max(score, 0);
    }

    /// <summary>The choices that fit a search text, the best ones first.</summary>
    public static List<BotNodeChoice> Search(IEnumerable<BotNodeChoice> choices, string search) {
      return choices.Select(c => (Choice: c, Score: Match(c.Name, search.Trim()))).Where(c => c.Score >= 0)
        .OrderByDescending(c => c.Score).Select(c => c.Choice).ToList();
    }
  }
}
#endif
