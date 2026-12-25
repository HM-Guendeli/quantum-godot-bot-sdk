#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;

  /// <summary>Compiles a <see cref="BotDocumentKind.HFSM"/> document.</summary>
  sealed class HfsmCompiler : BotCompiler {
    /// <summary>The length of <see cref="HFSMData"/>'s list of timers, one per level.</summary>
    const int MaxLevels = 8;

    readonly Dictionary<string, HFSMState> _states = new();
    readonly Dictionary<string, HFSMTransitionSet> _sets = new();
    readonly Dictionary<string, HFSMDecision> _decisions = new();
    readonly HashSet<string> _openDecisions = new();
    List<BotVariable> _events;

    public HfsmCompiler(BotDocument document, string name) : base(document, name) {
    }

    protected override void CompileDocument() {
      var root = CreateMain<HFSMRoot>(DocumentName, Main.Document.RootGuid, "Root");
      Result.Root = root;
      _events = Main.Variables.Where(v => v.Scope == BotVariableScope.Event).OrderBy(v => v.Name, StringComparer.Ordinal).ToList();
      root.EventsNames = _events.Select(v => v.Name).ToArray();
      foreach (var name in root.EventsNames.GroupBy(n => n).Where(g => g.Count() > 1 || g.Key.Length == 0)) {
        Main.Error(null, name.Key.Length == 0 ? "an event has no name" : $"there are two events called {name.Key}");
      }

      CreateFunctions(Main);
      CreateStates();
      root.StatesLinks = LinkChildren(BotGraphs.Root, null, 0);
      if (root.StatesLinks.Length == 0) {
        Main.Error(null, "the HFSM has no state");
      }
      CreateTransitions();
      CreateVariables(new[] { Main });
    }

    void CreateStates() {
      var nodes = Main.Nodes.OfType<StateNode>().Where(n => !n.Muted).ToList();
      if (nodes.Count > byte.MaxValue + 1) {
        Main.Error(null, $"an HFSM has at most {byte.MaxValue + 1} states, this one has {nodes.Count}");
        return;
      }
      foreach (var node in nodes) {
        var state = AddNodeAsset(Main, node, AssetObject.Create<HFSMState>(), "State_" + node.Name);
        state.Label = node.Name;
        state.Index = (byte)_states.Count;
        state.Transitions = Array.Empty<HFSMTransition>();
        state.ChildrenLinks = Array.Empty<AssetRef<HFSMState>>();
        state.OnEnterLinks = CreateActions(Main, node, BotSlots.OnEnter);
        state.OnUpdateLinks = CreateActions(Main, node, BotSlots.OnUpdate);
        state.OnExitLinks = CreateActions(Main, node, BotSlots.OnExit);
        _states.Add(node.Id, state);
      }
    }

    /// <summary>
    /// The states of a graph with the default state first, where an HFSM starts, and those below them. The default state
    /// swaps places with the first one, as in Unity.
    /// </summary>
    AssetRef<HFSMState>[] LinkChildren(string graph, HFSMState parent, int level) {
      var children = new List<HFSMState>();
      StateNode start = null;
      foreach (var node in Main.Nodes.OfType<StateNode>().Where(n => n.Graph == graph)) {
        if (node.IsDefault) {
          if (node.Muted) {
            Main.Error(node, "the default state cannot be muted");
          } else if (start != null) {
            Main.Error(node, $"{start.Name} is the default state already");
          }
          start = node;
        }
        if (!_states.TryGetValue(node.Id, out var state)) {
          continue;
        }
        children.Add(state);
        if (node.IsDefault) {
          (children[0], children[^1]) = (children[^1], children[0]);
        }
        state.Level = level;
        if (level == MaxLevels) {
          Main.Error(node, $"states can be nested at most {MaxLevels} deep");
          return Array.Empty<AssetRef<HFSMState>>();
        }
        if (parent != null) {
          state.ParentLink = parent;
        }
        state.ChildrenLinks = LinkChildren(node.Id, state, level + 1);
      }
      if (start == null && children.Count > 0) {
        Main.Error(Main.Find(graph), "one of the states must be the default state");
      }
      return children.Select(s => (AssetRef<HFSMState>)s).ToArray();
    }

    void CreateTransitions() {
      // The sets first: a transition may lead to one.
      var setNodes = Main.Nodes.OfType<TransitionSetNode>().Where(n => !n.Muted).ToList();
      foreach (var node in setNodes.Where(n => !n.IsAny)) {
        var set = AddNodeAsset(Main, node, AssetObject.Create<HFSMTransitionSet>(), "TransitionSet_" + node.Name);
        set.Label = node.Name;
        _sets.Add(node.Id, set);
      }

      // Higher priorities first; at the same priority ANY transitions come before a state's own, then the document's order counts.
      var transitions = Main.Nodes.OfType<TransitionNode>().Where(n => !n.Muted).OrderByDescending(n => n.Priority).ToList();
      var byState = _states.Keys.ToDictionary(id => id, _ => new List<(int Priority, HFSMTransition Transition)>());
      foreach (var any in setNodes.Where(n => n.IsAny)) {
        foreach (var node in transitions.Where(t => t.From == any.Id)) {
          if (!TryCreateTransition(node, out var transition)) {
            continue;
          }
          foreach (var state in Main.Nodes.OfType<StateNode>().Where(s => s.Graph == any.Graph && byState.ContainsKey(s.Id))) {
            if (any.States.Contains(state.Id) == any.OnlyListed) {
              byState[state.Id].Add((node.Priority, Copy(transition)));
            }
          }
        }
      }
      foreach (var node in transitions) {
        if (byState.TryGetValue(node.From, out var list) && TryCreateTransition(node, out var transition)) {
          list.Add((node.Priority, transition));
        } else if (Main.Find(node.From) == null) {
          Main.Warning(node, "the transition starts nowhere and is left out");
        }
      }
      foreach (var (id, list) in byState) {
        _states[id].Transitions = list.OrderByDescending(t => t.Priority).Select(t => t.Transition).ToArray();
      }
      foreach (var (id, set) in _sets) {
        set.Transitions = transitions.Where(t => t.From == id)
          .Select(t => TryCreateTransition(t, out var transition) ? transition : null).Where(t => t != null).ToArray();
      }
    }

    /// <summary>False when the target is muted, which leaves the transition out, or missing, which is an error.</summary>
    bool TryCreateTransition(TransitionNode node, out HFSMTransition transition) {
      transition = null;
      var target = Main.Find(node.To);
      if (target is PortalNode portal) {
        target = Main.Find(portal.Target);
        if (target == null) {
          Main.Error(portal, "the portal has no target");
          return false;
        }
      }
      if (target is { Muted: true }) {
        return false;
      }
      var result = new HFSMTransition { Id = node.Id };
      if (target is StateNode && _states.TryGetValue(target.Id, out var state)) {
        result.StateLink = state;
      } else if (target is TransitionSetNode && _sets.TryGetValue(target.Id, out var set)) {
        result.TransitionSetLink = set;
      } else {
        Main.Error(node, "the transition leads to no state or transition set");
        return false;
      }
      if (node.Event.Length > 0) {
        var index = _events.FindIndex(v => v.Id == node.Event);
        if (index < 0) {
          Main.Error(node, "its event no longer exists");
        }
        result.EventKey = index + 1;
      }
      if (Main.Source(node, BotSlots.Decision) is { } decision && CreateDecision(decision) is { } asset) {
        result.DecisionLink = asset;
      }
      transition = result;
      return true;
    }

    static HFSMTransition Copy(HFSMTransition source) => new() {
      Id = source.Id,
      EventKey = source.EventKey,
      DecisionLink = source.DecisionLink,
      StateLink = source.StateLink,
      TransitionSetLink = source.TransitionSetLink,
    };

    HFSMDecision CreateDecision(BotNode node) {
      if (_decisions.TryGetValue(node.Id, out var decision)) {
        return decision;
      }
      if (!Main.TryGetAsset<HFSMDecision>(node, out var source)) {
        return null;
      }
      if (!_openDecisions.Add(node.Id)) {
        Main.Error(node, "it is linked back to itself");
        return null;
      }
      decision = (HFSMDecision)BotObjects.Copy(source);
      Main.SetFields(node, decision);
      decision.Label = node.Name != source.GetType().Name ? node.Name : "";
      if (decision is HFSMLogicalDecision logical) {
        logical.Decisions = Operands(node).Select(CreateDecision).Where(d => d != null).Select(d => (AssetRef<HFSMDecision>)d).ToArray();
        if (logical.Decisions.Length == 0) {
          Main.Error(node, "it has no decision linked");
        }
      }
      AddNodeAsset(Main, node, decision, source.GetType().Name);
      _decisions.Add(node.Id, decision);
      _openDecisions.Remove(node.Id);
      return decision;
    }

    /// <summary>The nodes linked to the operands of a logical decision, in the order of the slots.</summary>
    IEnumerable<BotNode> Operands(BotNode node) {
      return Main.Document.Links
        .Where(l => l.To == node.Id && l.ToSlot.StartsWith(BotSlots.DecisionsPrefix, StringComparison.Ordinal))
        .OrderBy(l => int.TryParse(l.ToSlot.AsSpan(BotSlots.DecisionsPrefix.Length), out var index) ? index : int.MaxValue)
        .Select(l => Main.Find(l.From)).Where(n => n != null);
    }
  }
}
#endif
