namespace Quantum.Tests {
  using System.Linq;
  using Quantum.BotSDK.Editor;
  using Assert = NUnit.Framework.Assert;

  /// <summary>The changes and rules of the visual editor.</summary>
  public class EditTests {
    /// <summary>States a (default, with the inner states a1 and a2) and b, a transition a>b with a decision, and an ANY node.</summary>
    static DocumentBuilder Machine() {
      var d = new DocumentBuilder(BotDocumentKind.HFSM);
      d.State("a", true);
      d.State("b");
      d.State("a1", true, "a");
      d.State("a2", graph: "a");
      d.Variable("Go", BotVariableScope.Event);
      d.Transition("a", "b", trigger: "Go");
      d.Asset<HFSMNotDecision>("not", graph: "a>b");
      d.Asset<TrueDecision>("true", graph: "a>b");
      d.Link("not", BotSlots.Result, "a>b", BotSlots.Decision);
      d.Link("true", BotSlots.Result, "not", BotSlots.DecisionsPrefix + "0");
      d.Add(new TransitionSetNode { IsAny = true, States = new[] { "a" } }, "any");
      d.Transition("any", "b");
      return d;
    }

    [Test]
    public void DeletingAStateLeavesNothingBehind() {
      var d = Machine();
      d.Document.Notes.Add(new BotNote { Id = "frame", Nodes = new[] { "a" } });
      d.Document.Notes.Add(new BotNote { Id = "inner", Graph = "a" });
      d.Document.Notes.Add(new BotNote { Id = "sticky" });
      BotEdits.Delete(d.Document, new[] { "a" });
      Assert.That(d.Document.Nodes.Where(n => n is not AssetNode).Select(n => n.Id), Is.EqualTo(new[] { "b", "any", "any>b" }));
      Assert.That(d.Document.Nodes.OfType<AssetNode>().Select(n => n.Graph).Distinct(), Is.EqualTo(new[] { "b" }));
      Assert.That(d.Document.Links.All(l => l.From == "b"));
      Assert.That(((TransitionSetNode)d.Document.FindNode("any")).States, Is.Empty);
      Assert.That(d.Document.Notes.Select(n => n.Id), Is.EqualTo(new[] { "sticky" }));
      Assert.That(((StateNode)d.Document.FindNode("b")).IsDefault);
      d.CompileWithoutErrors();
    }

    [Test]
    public void DeletingAVariableClearsItsUses() {
      var d = Machine();
      d.Variable("Constant", BotVariableScope.Constant, AIConfig.EValueType.Int);
      d.Asset<EveryFieldAction>("action", graph: "b");
      d.Feed("Constant", "action", "Int");
      d.Feed("Go", "action", "Text");
      BotEdits.DeleteVariable(d.Document, "Constant");
      BotEdits.DeleteVariable(d.Document, "Go");
      Assert.That(d.Document.Nodes.OfType<VariableNode>(), Is.Empty);
      Assert.That(d.Document.Links.Where(l => l.To == "action"), Is.Empty);
      Assert.That(((TransitionNode)d.Document.FindNode("a>b")).Event, Is.Empty);
      d.CompileWithoutErrors();
    }

    [Test]
    public void PastedStatesBringEverythingInsideThem() {
      var d = Machine();
      d.Document.FindNode("a").Guid = 5;
      var before = d.Document.Nodes.Count;
      var copy = BotEdits.Copy(d.Document, new[] { "a", "b" });
      BotEdits.Delete(d.Document, new[] { "any" });
      foreach (var _ in new[] { 1, 2 }) {
        var pasted = BotEdits.Paste(d.Document, copy, BotGraphs.Root, 10, 20);
        Assert.That(pasted, Has.Count.EqualTo(3), "both states and the transition between them");
        Assert.That(pasted.Select(d.Document.FindNode).OfType<StateNode>().All(s => !s.IsDefault && s.Guid == 0));
      }
      Assert.That(d.Document.Nodes, Has.Count.EqualTo(3 * (before - 2)));
      Assert.That(d.Document.Nodes.Select(n => n.Id).Distinct().Count(), Is.EqualTo(d.Document.Nodes.Count));
      Assert.That(BotEdits.States(d.Document, BotGraphs.Root).Select(s => s.Name), Is.EqualTo(new[] { "a", "b", "a2", "b2", "a3", "b3" }));
      var result = d.CompileWithoutErrors();
      var second = result.Assets.Select(a => a.Asset).OfType<HFSMState>().Single(s => s.Label == "a2" && s.Level == 0);
      Assert.That(second.ChildrenLinks, Has.Length.EqualTo(2));
      Assert.That(second.Transitions.Single().EventKey, Is.EqualTo(1));
      Assert.That(second.Transitions.Single().DecisionLink.Id, Is.Not.EqualTo(result.Get<HFSMState>("a").Transitions.Single().DecisionLink.Id));
    }

    [Test]
    public void PastingIntoAnotherDocumentTakesVariablesAlong() {
      var d = Machine();
      d.Variable("Constant", BotVariableScope.Constant, AIConfig.EValueType.Int);
      d.Asset<EveryFieldAction>("action", graph: "b");
      d.Feed("Constant", "action", "Int");
      var other = new DocumentBuilder(BotDocumentKind.HFSM, "other");
      other.Variable("Go", BotVariableScope.Event).Id = "own";
      Assert.That(d.Document.Links.Any(l => l.To == "action"));
      BotEdits.Paste(other.Document, BotEdits.Copy(d.Document, new[] { "a", "b" }), BotGraphs.Root, 0, 0);
      Assert.That(other.Document.Variables.Select(v => (v.Id, v.Name)), Is.EqualTo(new[] { ("own", "Go"), ("Constant", "Constant") }));
      Assert.That(other.Document.Nodes.OfType<TransitionNode>().Single().Event, Is.EqualTo("own"));
      Assert.That(BotEdits.States(other.Document, BotGraphs.Root).Count(s => s.IsDefault), Is.EqualTo(1));
      other.CompileWithoutErrors();
    }

    [Test]
    public void ASlotKeepsOneLink() {
      var d = Machine();
      foreach (var id in new[] { "x", "y" }) {
        d.Asset<SayAction>(id, graph: "a");
      }
      BotEdits.Connect(d.Document, "OnEnter a", BotSlots.Next, "x", BotSlots.In);
      BotEdits.Connect(d.Document, "OnEnter a", BotSlots.Next, "y", BotSlots.In);
      Assert.That(d.Document.Links.Where(l => l.From == "OnEnter a").Select(l => l.To), Is.EqualTo(new[] { "y" }));
      BotEdits.Connect(d.Document, "x", BotSlots.Next, "y", BotSlots.In);
      Assert.That(d.Document.Links.Where(l => l.To == "y").Select(l => l.From), Is.EqualTo(new[] { "x" }));
    }

    /// <summary>The editor refuses a link exactly when the compiler reports an error for it.</summary>
    [Test]
    public void LinkRulesAgreeWithTheCompiler() {
      var scopes = new[] { BotVariableScope.Constant, BotVariableScope.Blackboard, BotVariableScope.Config, BotVariableScope.Event };
      var types = new[] { AIConfig.EValueType.Int, AIConfig.EValueType.Bool, AIConfig.EValueType.FP, AIConfig.EValueType.String, AIConfig.EValueType.AssetRef };
      foreach (var scope in scopes) {
        foreach (var type in types) {
          foreach (var field in BotSlotRules.Fields(new EveryFieldAction()).Select(f => f.Name)) {
            var d = new DocumentBuilder(BotDocumentKind.HFSM);
            d.State("a", true);
            d.Asset<EveryFieldAction>("action", graph: "a");
            BotEdits.Connect(d.Document, "OnEnter a", BotSlots.Next, "action", BotSlots.In);
            d.Variable("V", scope, type);
            d.Add(new VariableNode { Variable = "V" }, "v", "a");
            var slot = BotSlotRules.Outputs(d.Document, d.Document.FindNode("v")).FirstOrDefault(s => BotSlotRules.CanConnect(d.Document, "v", s, "action", field));
            d.Link("v", slot ?? BotSlots.Value, "action", field);
            // A blackboard has no texts, whatever the link does.
            Assert.That(d.Compile().Messages.All(m => !m.IsError || m.NodeId != "action"), Is.EqualTo(slot != null), $"{scope} {type} to {field}");
          }
        }
      }
    }

    [Test]
    public void LinksThatMakeNoSenseAreRefused() {
      var d = Machine();
      Assert.That(BotSlotRules.CanConnect(d.Document, "not", BotSlots.Result, "true", BotSlots.DecisionsPrefix + "0"), Is.False, "a loop");
      Assert.That(BotSlotRules.CanConnect(d.Document, "OnEnter a", BotSlots.Next, "OnEnter a", BotSlots.In), Is.False, "to itself");
      Assert.That(BotSlotRules.CanConnect(d.Document, "OnEnter a", BotSlots.Next, "a>b", BotSlots.Decision), Is.False, "an action as decision");
      d.Asset<Seven>("seven", graph: "a");
      d.Asset<EveryFieldAction>("action", graph: "a");
      Assert.That(BotSlotRules.CanConnect(d.Document, "seven", BotSlots.Result, "action", "IntParam"));
      Assert.That(BotSlotRules.CanConnect(d.Document, "seven", BotSlots.Result, "action", "FPParam"), Is.False);
      Assert.That(BotSlotRules.FindSlot(d.Document, new AssetNode { Asset = new Seven() }, "action", "IntParam", false), Is.EqualTo(BotSlots.Result));
      Assert.That(BotSlotRules.FindSlot(d.Document, new AssetNode { Asset = new SayAction() }, "action", BotSlots.Next, true), Is.EqualTo(BotSlots.In));
      Assert.That(BotSlotRules.FindSlot(d.Document, new StateNode(), "a", BotSlots.In, true), Is.EqualTo(BotSlots.In));
      Assert.That(BotSlotRules.FindSlot(d.Document, new TransitionSetNode { IsAny = true }, "a", BotSlots.In, true), Is.Null, "nothing leads to ANY");
    }

    [Test]
    public void ChoicesDependOnTheGraph() {
      var d = Machine();
      string[] Names(string graph) => BotNodeChoice.For(d.Document, graph).Select(c => c.Name).ToArray();
      Assert.That(Names(BotGraphs.Root), Is.EqualTo(new[] { "State", "Transition Set", "ANY", "Portal" }));
      Assert.That(Names("a"), Does.Contain("DebugAction").And.Contain("State").And.Contain("Go").And.Not.Contain("TrueDecision"));
      Assert.That(Names("a>b"), Does.Contain("TrueDecision").And.Contain("AIFunctionAND").And.Not.Contain("State").And.Not.Contain("DebugAction"));
      Assert.That(Names("a>b"), Does.Not.Contain("AIFunction").And.Not.Contain("ResponseCurve"));
      Assert.That(BotNodeChoice.For(d.Document, "a").All(c => c.Create() is not AssetNode { Asset: null }));
      Assert.That(BotNodeChoice.Search(BotNodeChoice.For(d.Document, "a"), "setblackint").First().Name, Is.EqualTo("SetBlackboardInt"));
      Assert.That(BotNodeChoice.Match("SetBlackboardInt", "xyz"), Is.EqualTo(-1));
    }
  }
}
