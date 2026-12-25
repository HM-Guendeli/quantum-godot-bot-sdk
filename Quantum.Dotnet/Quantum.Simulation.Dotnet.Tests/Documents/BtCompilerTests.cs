namespace Quantum.Tests {
  using System;
  using System.Linq;
  using Quantum.BotSDK.Editor;
  using Assert = NUnit.Framework.Assert;

  public class BtCompilerTests {
    static string Play(BotCompilerResult result) {
      using var w = new BotWorld();
      w.Add(result);
      SayAction.Said.Clear();
      w.Start(bt: (BTRoot)result.Root);
      w.Step();
      return string.Join(" ", SayAction.Said);
    }

    static DocumentBuilder Shared(string id = "shared") {
      var d = new DocumentBuilder(BotDocumentKind.BT, id);
      d.Child<BTSequence>("root", "s");
      d.Asset<PassDecorator>("pass", graph: "s");
      d.Link("s", BotSlots.Decorators, "pass");
      d.Leaf("s", "x", 1);
      d.Leaf("s", "y", 2);
      return d;
    }

    static void Use(DocumentBuilder d, string parent, string node, string document, int x) {
      d.Add(new SharedTreeNode { Document = document }, node).X = x;
      d.Link(parent, BotSlots.Children, node);
    }

    [Test]
    public void ChildrenAreOrderedByPosition() {
      var d = new DocumentBuilder(BotDocumentKind.BT);
      d.Child<BTSequence>("root", "s");
      d.Leaf("s", "right", 30);
      d.Leaf("s", "left", -10);
      d.Leaf("s", "middle", 5);
      d.Leaf("s", "muted", 6);
      d.Document.Links.Single(l => l.To == "muted").Muted = true;
      d.Leaf("nothing", "unreachable");
      var result = d.CompileWithoutErrors();
      Assert.That(result.Ids(result.Get<BTSequence>("s").Children), Is.EqualTo(new[] { "left", "middle", "right" }));
      Assert.That(result.Assets, Has.Count.EqualTo(5), "only what the root reaches");
      Assert.That(Play(result), Is.EqualTo("left middle right"));
    }

    [Test]
    public void DecoratorsAndServicesAreChained() {
      var d = new DocumentBuilder(BotDocumentKind.BT);
      d.Child<BTSequence>("root", "s", init: s => s.IsDynamic = true);
      d.Leaf("s", "leaf");
      foreach (var node in new[] { "s", "leaf" }) {
        d.Asset<PassDecorator>(node + "1", graph: node);
        d.Asset<PassDecorator>(node + "2", graph: node);
        d.Link(node, BotSlots.Decorators, node + "1");
        d.Link(node + "1", BotSlots.Next, node + "2");
        d.Asset<DebugService>(node + "S", graph: node);
        d.Link(node, BotSlots.Services, node + "S");
      }
      var result = d.CompileWithoutErrors();
      var root = (BTRoot)result.Root;
      Assert.That(result.Ids(new[] { root.Child }), Is.EqualTo(new[] { "s1" }));
      Assert.That(result.Ids(new[] { result.Get<PassDecorator>("s1").Child, result.Get<PassDecorator>("s2").Child }), Is.EqualTo(new[] { "s2", "s" }));
      Assert.That(result.Ids(result.Get<BTSequence>("s").Children), Is.EqualTo(new[] { "leaf1" }));
      Assert.That(result.Ids(new[] { result.Get<BTSequence>("s").TopmostDecorator }), Is.EqualTo(new[] { "s1" }));
      Assert.That(new[] { "s", "s1", "s2", "leaf", "leaf1", "leaf2" }.Select(n => result.Get<BTNode>(n).Id), Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6 }));
      Assert.That(new[] { "sS", "leafS" }.Select(n => result.Get<BTService>(n).Id), Is.EqualTo(new[] { 0, 1 }));
      Assert.That(root.NodesAmount, Is.EqualTo(7));
      var indices = new[] { "s1", "s2", "leaf1", "leaf2" }.Select(n => result.Get<PassDecorator>(n).Index.Index).Append(result.Get<BTSequence>("s").CurrentChildIndex.Index);
      Assert.That(indices, Is.EquivalentTo(new[] { 0, 1, 2, 3, 4 }));
      Assert.That(root.NodeDataAmount, Is.EqualTo(5));
      Assert.That(Play(result), Is.EqualTo("leaf"));
    }

    [Test]
    public void SharedTreeIsCompiledForEveryUse() {
      var d = new DocumentBuilder(BotDocumentKind.BT);
      d.Child<BTSequence>("root", "main");
      Use(d, "main", "u2", "shared", 20);
      d.Leaf("main", "between", 10);
      Use(d, "main", "u1", "shared", 0);
      var shared = Shared();
      shared.Variable("Count", BotVariableScope.Blackboard, AIConfig.EValueType.Int, new AIConfig.Value { Integer = 3 });
      var result = d.CompileWithoutErrors(shared.Document);
      Assert.That(result.Ids(result.Get<BTSequence>("main").Children), Is.EqualTo(new[] { "pass/u1", "between", "pass/u2" }));
      Assert.That(result.Ids(new[] { result.Get<PassDecorator>("pass/u1").Child }), Is.EqualTo(new[] { "s/u1" }));
      Assert.That(result.Ids(result.Get<BTSequence>("s/u2").Children), Is.EqualTo(new[] { "x/u2", "y/u2" }));
      var nodes = result.Assets.Select(a => a.Asset).OfType<BTNode>().ToList();
      Assert.That(nodes.Select(n => n.Id), Is.EquivalentTo(Enumerable.Range(0, ((BTRoot)result.Root).NodesAmount)));
      Assert.That(result.Blackboard.Entries.Select(e => e.Key.Key), Is.EqualTo(new[] { "Count" }));
      Assert.That(result.BlackboardInitializer.InitialValues.Single().Value.AsInteger, Is.EqualTo(3));
      Assert.That(Play(result), Is.EqualTo("x y between x y"));
    }

    [Test]
    public void SharedTreesCanBeNestedAndBeTheWholeTree() {
      var d = new DocumentBuilder(BotDocumentKind.BT);
      Use(d, "root", "outer", "middle", 0);
      var middle = new DocumentBuilder(BotDocumentKind.BT, "middle");
      Use(middle, "root", "inner", "shared", 0);
      var result = d.CompileWithoutErrors(middle.Document, Shared().Document);
      Assert.That(result.Ids(new[] { ((BTRoot)result.Root).Child }), Is.EqualTo(new[] { "pass/inner/outer" }));
      Assert.That(Play(result), Is.EqualTo("x y"));
    }

    [Test]
    public void MistakesAreErrorsOfTheirNode() {
      new DocumentBuilder(BotDocumentKind.BT).AssertError("root", "no child");

      var missing = new DocumentBuilder(BotDocumentKind.BT);
      Use(missing, "root", "use", "gone", 0);
      missing.AssertError("use", "does not exist");

      var self = new DocumentBuilder(BotDocumentKind.BT);
      Use(self, "root", "use", "doc", 0);
      self.AssertError("use", "contains this tree again", self.Document);

      var other = new DocumentBuilder(BotDocumentKind.BT);
      Use(other, "root", "use", "hfsm", 0);
      other.AssertError("use", "not a behaviour tree", new DocumentBuilder(BotDocumentKind.HFSM, "hfsm").Document);

      var loop = new DocumentBuilder(BotDocumentKind.BT);
      loop.Child<BTSequence>("root", "s");
      loop.Link("s", BotSlots.Children, "s");
      loop.AssertError("s", "several parents");

      var wrong = new DocumentBuilder(BotDocumentKind.BT);
      wrong.Child<PassDecorator>("root", "decorator");
      wrong.AssertError("decorator", "must be a composite");
    }
  }
}
