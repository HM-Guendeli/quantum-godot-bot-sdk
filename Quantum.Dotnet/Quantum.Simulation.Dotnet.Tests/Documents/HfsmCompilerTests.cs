namespace Quantum.Tests {
  using System;
  using System.Linq;
  using Quantum.BotSDK.Editor;
  using Assert = NUnit.Framework.Assert;

  public class HfsmCompilerTests {
    static DocumentBuilder Machine(params string[] states) {
      var d = new DocumentBuilder(BotDocumentKind.HFSM);
      foreach (var state in states) {
        d.State(state, state == states[0]);
      }
      return d;
    }

    static string[] Transitions(BotCompilerResult result, string state) => result.Get<HFSMState>(state).Transitions.Select(t => t.Id).ToArray();

    /// <summary>Runs the document for some ticks, with events between them, and returns what its states said.</summary>
    static string Play(BotCompilerResult result, params string[] events) {
      using var w = new BotWorld();
      w.Add(result);
      SayAction.Said.Clear();
      w.Start(hfsm: (HFSMRoot)result.Root);
      w.Step();
      foreach (var name in events) {
        HFSMManager.TriggerEvent(w.Frame, w.Bot, name);
        w.Step();
      }
      return string.Join(" ", SayAction.Said);
    }

    [Test]
    public void DefaultStateComesFirst() {
      var d = new DocumentBuilder(BotDocumentKind.HFSM);
      d.State("a");
      d.State("b");
      d.State("c", true);
      d.State("c1", graph: "c");
      d.State("c2", true, "c");
      var result = d.CompileWithoutErrors();
      Assert.That(result.Ids(((HFSMRoot)result.Root).StatesLinks), Is.EqualTo(new[] { "c", "b", "a" }));
      Assert.That(result.Ids(result.Get<HFSMState>("c").ChildrenLinks), Is.EqualTo(new[] { "c2", "c1" }));
      Assert.That(result.Get<HFSMState>("c1").ParentLink.Id, Is.EqualTo(result.Get<HFSMState>("c").Guid));
      Assert.That(result.Get<HFSMState>("c1").Level, Is.EqualTo(1));
      Assert.That(Play(result), Is.EqualTo("+c +c2 c c2"));
    }

    [Test]
    public void AnyTransitionsGoToTheStatesOfTheirGraph() {
      var d = Machine("a", "b", "c");
      d.State("inner", true, "a");
      d.Variable("Go", BotVariableScope.Event);
      d.Add(new TransitionSetNode { IsAny = true, States = new[] { "c" } }, "any");
      d.Transition("any", "c", trigger: "Go");
      d.Transition("a", "b", trigger: "Go");
      var result = d.CompileWithoutErrors();
      Assert.That(Transitions(result, "a"), Is.EqualTo(new[] { "any>c", "a>b" }), "ANY transitions come before the state's own");
      Assert.That(Transitions(result, "b"), Is.EqualTo(new[] { "any>c" }));
      Assert.That(Transitions(result, "c"), Is.Empty);
      Assert.That(Transitions(result, "inner"), Is.Empty);
      Assert.That(result.Assets.Select(a => a.Asset).OfType<HFSMTransitionSet>(), Is.Empty);
      Assert.That(Play(result, "Go"), Is.EqualTo("+a +inner a inner -inner -a +c c"));
    }

    [Test]
    public void AnyTransitionsGoOnlyToTheListedStates() {
      var d = Machine("a", "b", "c");
      d.Add(new TransitionSetNode { IsAny = true, OnlyListed = true, States = new[] { "b" } }, "any");
      d.Transition("any", "c");
      var result = d.CompileWithoutErrors();
      Assert.That(new[] { "a", "b", "c" }.Where(s => Transitions(result, s).Length > 0), Is.EqualTo(new[] { "b" }));
    }

    [Test]
    public void HigherPrioritiesComeFirst() {
      var d = Machine("a", "b", "c", "e");
      d.Add(new TransitionSetNode { IsAny = true, States = new[] { "b", "c", "e" } }, "any");
      d.Transition("a", "b", 1);
      d.Transition("a", "c", 5);
      d.Transition("a", "e", 1);
      d.Transition("any", "e", 1);
      Assert.That(Transitions(d.CompileWithoutErrors(), "a"), Is.EqualTo(new[] { "a>c", "any>e", "a>b", "a>e" }));
    }

    [Test]
    public void PortalLeadsToItsTarget() {
      var d = Machine("a", "b");
      d.State("inner", true, "a");
      d.Variable("Go", BotVariableScope.Event);
      d.Add(new PortalNode { Target = "b" }, "portal", "a");
      d.Transition("inner", "portal", trigger: "Go");
      var result = d.CompileWithoutErrors();
      Assert.That(result.Get<HFSMState>("inner").Transitions.Single().StateLink.Id, Is.EqualTo(result.Get<HFSMState>("b").Guid));
      Assert.That(Play(result, "Go"), Is.EqualTo("+a +inner a inner -inner -a +b b"));
    }

    [Test]
    public void TransitionSetIsAnAssetWithItsOwnTransitions() {
      var d = Machine("a", "b", "c");
      d.Variable("Go", BotVariableScope.Event);
      d.Variable("Alternative", BotVariableScope.Event);
      d.Add(new TransitionSetNode(), "set");
      d.Transition("a", "set", trigger: "Go");
      d.Asset<HFSMNotDecision>("not", graph: "set>b");
      d.Asset<TrueDecision>("true", graph: "set>b");
      d.Transition("set", "b", 3);
      d.Transition("set", "c");
      d.Link("not", BotSlots.Result, "set>b", BotSlots.Decision);
      d.Link("true", BotSlots.Result, "not", BotSlots.DecisionsPrefix + "0");
      var result = d.CompileWithoutErrors();
      Assert.That(((HFSMRoot)result.Root).EventsNames, Is.EqualTo(new[] { "Alternative", "Go" }));
      var transition = result.Get<HFSMState>("a").Transitions.Single();
      Assert.That(transition.TransitionSetLink.Id, Is.EqualTo(result.Get<HFSMTransitionSet>("set").Guid));
      Assert.That(!transition.StateLink.Id.IsValid);
      Assert.That(transition.EventKey, Is.EqualTo(2));
      Assert.That(result.Get<HFSMTransitionSet>("set").Transitions.Select(t => t.Id), Is.EqualTo(new[] { "set>b", "set>c" }));
      Assert.That(Play(result, "Go"), Is.EqualTo("+a a -a +c c"));
    }

    [Test]
    public void MutedItemsAreLeftOut() {
      var d = Machine("a", "b", "c");
      d.Document.FindNode("b").Muted = true;
      d.Transition("a", "b");
      d.Transition("b", "c");
      d.Transition("a", "c").Muted = true;
      d.Asset<SayAction>("second", a => a.Text = "2", "a");
      d.Asset<SayAction>("third", a => a.Text = "3", "a");
      d.Link("OnUpdate a", BotSlots.Next, "second");
      d.Link("second", BotSlots.Next, "third");
      d.Document.FindNode("second").Muted = true;
      var result = d.CompileWithoutErrors();
      Assert.That(result.Ids(((HFSMRoot)result.Root).StatesLinks), Is.EqualTo(new[] { "a", "c" }));
      Assert.That(Transitions(result, "a"), Is.Empty);
      Assert.That(Play(result), Is.EqualTo("+a a 3"));
    }

    [Test]
    public void LogicalDecisionsTakeTheirOperandsInOrder() {
      var d = Machine("a", "b");
      d.Transition("a", "b");
      d.Asset<HFSMAndDecision>("and");
      foreach (var (id, slot) in new[] { ("second", 1), ("eleventh", 10), ("first", 0) }) {
        d.Asset<TrueDecision>(id);
        d.Link(id, BotSlots.Result, "and", BotSlots.DecisionsPrefix + slot);
      }
      d.Link("and", BotSlots.Result, "a>b", BotSlots.Decision);
      var result = d.CompileWithoutErrors();
      Assert.That(result.Ids(result.Get<HFSMAndDecision>("and").Decisions), Is.EqualTo(new[] { "first", "second", "eleventh" }));
      Assert.That(Play(result), Is.EqualTo("+a a -a +b"));
    }

    [Test]
    public void MistakesAreErrorsOfTheirNode() {
      var none = new DocumentBuilder(BotDocumentKind.HFSM);
      none.AssertError("", "no state");

      var noDefault = Machine("a");
      ((StateNode)noDefault.Document.FindNode("a")).IsDefault = false;
      noDefault.AssertError("", "default state");

      var noInnerDefault = Machine("a");
      noInnerDefault.State("inner", graph: "a");
      noInnerDefault.AssertError("a", "default state");

      var muted = Machine("a", "b");
      muted.Document.FindNode("a").Muted = true;
      muted.AssertError("a", "muted");

      var nowhere = Machine("a");
      nowhere.Transition("a", "gone");
      nowhere.AssertError("a>gone", "leads to no state");

      var loop = Machine("a", "b");
      loop.Transition("a", "b");
      loop.Asset<HFSMNotDecision>("not");
      loop.Link("not", BotSlots.Result, "a>b", BotSlots.Decision);
      loop.Link("not", BotSlots.Result, "not", BotSlots.DecisionsPrefix + "0");
      Assert.That(loop.Compile().Messages.First().Text, Does.Contain("linked back to itself"));

      var actions = Machine("a");
      actions.Link("OnEnter a", BotSlots.Next, "OnEnter a");
      actions.AssertError("OnEnter a", "linked back to itself");

      var deep = Machine("0");
      for (var i = 1; i <= 8; ++i) {
        deep.State($"{i}", true, $"{i - 1}");
      }
      deep.AssertError("8", "nested");

      var missing = Machine("a");
      missing.Add(new AssetNode { MissingClass = "Quantum.Gone" }, "missing");
      missing.Link("OnExit a", BotSlots.Next, "missing");
      missing.AssertError("missing", "Quantum.Gone");
    }

    [Test]
    public void CompilingTwiceGivesTheSameAssets() {
      var d = Machine("a", "b");
      d.Transition("a", "b");
      var (first, second) = (d.CompileWithoutErrors(), d.CompileWithoutErrors());
      Assert.That(second.Assets.Select(a => (a.Name, a.Asset.Guid.Value)), Is.EqualTo(first.Assets.Select(a => (a.Name, a.Asset.Guid.Value))));
      Assert.That(first.Assets.Zip(second.Assets).SelectMany(p => AssetComparer.Compare(p.First.Asset, p.Second.Asset)), Is.Empty);
      Assert.That(first.Assets.All(a => a.Asset.Guid.IsValid && (a.Asset.Guid.Value & AssetGuid.ReservedBits) == 0));
      d.Document.FindNode("a").Guid = 77;
      Assert.That(d.CompileWithoutErrors().Get<HFSMState>("a").Guid.Value, Is.EqualTo(77));
    }
  }
}
