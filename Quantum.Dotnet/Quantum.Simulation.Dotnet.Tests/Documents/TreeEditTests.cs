namespace Quantum.Tests {
  using System.Linq;
  using Quantum.BotSDK.Editor;
  using Assert = NUnit.Framework.Assert;

  /// <summary>The changes and rules of the visual editor for behaviour trees.</summary>
  public class TreeEditTests {
    /// <summary>root > sequence > (right leaf, inner selector > (deep leaf), left leaf), created in this order.</summary>
    static DocumentBuilder Tree() {
      var d = new DocumentBuilder(BotDocumentKind.BT);
      d.Child<BTSequence>("root", "sequence");
      d.Leaf("sequence", "right", 300);
      d.Child<BTSelector>("sequence", "inner", 200);
      d.Leaf("inner", "deep", 0);
      d.Leaf("sequence", "left", 100);
      d.Asset<PassDecorator>("first", graph: "inner");
      d.Asset<PassDecorator>("second", graph: "inner");
      d.Asset<DebugService>("service", graph: "inner");
      d.Link("inner", BotSlots.Decorators, "first");
      d.Link("first", BotSlots.Next, "second");
      d.Link("inner", BotSlots.Services, "service");
      return d;
    }

    static bool CanConnect(DocumentBuilder d, string from, string slot, string to) => BotSlotRules.CanConnect(d.Document, from, slot, to, BotSlots.In);

    [Test]
    public void NumbersFollowThePositions() {
      var d = Tree();
      string Order() => string.Join(" ", BotTree.Order(d.Document).OrderBy(o => o.Value).Select(o => o.Key));
      Assert.That(Order(), Is.EqualTo("sequence left inner deep right"));
      d.Document.FindNode("right").X = 0;
      Assert.That(Order(), Is.EqualTo("sequence right left inner deep"));
      BotTree.ParentLink(d.Document, "inner").Muted = true;
      Assert.That(Order(), Is.EqualTo("sequence right left"));
      Assert.That(d.CompileWithoutErrors().Get<BTSequence>("sequence").Children, Has.Length.EqualTo(2));
    }

    [Test]
    public void OnlyTreeNodesBecomeChildren() {
      var d = Tree();
      d.Add(new SharedTreeNode(), "shared");
      d.Asset<WaitLeaf>("free");
      Assert.That(CanConnect(d, "inner", BotSlots.Children, "free"));
      Assert.That(CanConnect(d, "root", BotSlots.Children, "shared"));
      Assert.That(CanConnect(d, "inner", BotSlots.Children, "sequence"), Is.False, "a loop");
      Assert.That(CanConnect(d, "inner", BotSlots.Children, "root"), Is.False);
      Assert.That(CanConnect(d, "inner", BotSlots.Children, "first"), Is.False, "a decorator as child");
      Assert.That(CanConnect(d, "inner", BotSlots.Decorators, "second"));
      Assert.That(CanConnect(d, "inner", BotSlots.Decorators, "service"), Is.False);
      Assert.That(CanConnect(d, "second", BotSlots.Next, "first"), Is.False, "a loop of decorators");
      Assert.That(CanConnect(d, "second", BotSlots.Next, "service"), Is.False);
    }

    [Test]
    public void ANodeHasOneParentAndTheRootOneChild() {
      var d = Tree();
      BotEdits.Connect(d.Document, "inner", BotSlots.Children, "left", BotSlots.In);
      Assert.That(BotTree.Children(d.Document, "inner").Select(n => n.Id), Is.EqualTo(new[] { "deep", "left" }));
      Assert.That(BotTree.Children(d.Document, "sequence").Select(n => n.Id), Is.EqualTo(new[] { "inner", "right" }));
      BotEdits.Connect(d.Document, "root", BotSlots.Children, "inner", BotSlots.In);
      Assert.That(BotTree.Children(d.Document, "root").Select(n => n.Id), Is.EqualTo(new[] { "inner" }));
      d.CompileWithoutErrors();
    }

    [Test]
    public void TheRootCannotBeDeletedOrCopied() {
      var d = Tree();
      BotEdits.Delete(d.Document, new[] { "root", "inner" });
      Assert.That(d.Document.Nodes.Select(n => n.Id), Is.EqualTo(new[] { "root", "sequence", "right", "deep", "left" }));
      var copy = BotEdits.Copy(d.Document, new[] { "root", "sequence", "left" });
      Assert.That(copy.Nodes.Select(n => n.Id), Is.EqualTo(new[] { "sequence", "left" }));
      d.CompileWithoutErrors();
    }

    [Test]
    public void ACopiedNodeKeepsItsDecoratorsAndServices() {
      var d = Tree();
      var pasted = BotEdits.Paste(d.Document, BotEdits.Copy(d.Document, new[] { "inner", "deep" }), BotGraphs.Root, 10, 10);
      var inner = pasted.Single(id => d.Document.FindNode(id) is AssetNode { Asset: BTSelector });
      Assert.That(BotEdits.Chain(d.Document, inner, BotSlots.Decorators).Select(n => n.Name), Is.EqualTo(new[] { "first", "second" }));
      Assert.That(BotEdits.Chain(d.Document, inner, BotSlots.Services), Has.Count.EqualTo(1));
      Assert.That(BotTree.Children(d.Document, inner).Count(), Is.EqualTo(1));
      Assert.That(BotTree.ParentLink(d.Document, inner), Is.Null);
      BotEdits.Connect(d.Document, "sequence", BotSlots.Children, inner, BotSlots.In);
      d.CompileWithoutErrors();
    }

    [Test]
    public void AConvertedNodeKeepsWhatFits() {
      var d = Tree();
      ((BTSequence)((AssetNode)d.Document.FindNode("sequence")).Asset).IsDynamic = true;
      BotTree.Convert(d.Document, (AssetNode)d.Document.FindNode("sequence"), new BTSelector());
      Assert.That(((AssetNode)d.Document.FindNode("sequence")).Asset, Is.TypeOf<BTSelector>().With.Property(nameof(BTNode.NodeType)).EqualTo(BTNodeType.Composite));
      Assert.That(((BTSelector)((AssetNode)d.Document.FindNode("sequence")).Asset).IsDynamic);
      Assert.That(BotTree.Children(d.Document, "sequence").Count(), Is.EqualTo(3));
      Assert.That(d.Document.FindNode("sequence").Name, Is.EqualTo("sequence"), "the user named it");

      BotTree.Convert(d.Document, (AssetNode)d.Document.FindNode("inner"), new WaitLeaf());
      Assert.That(BotTree.Children(d.Document, "inner"), Is.Empty);
      Assert.That(BotEdits.Chain(d.Document, "inner", BotSlots.Decorators), Has.Count.EqualTo(2));
      Assert.That(BotTree.ParentLink(d.Document, "inner"), Is.Not.Null);
      Assert.That(d.CompileWithoutErrors().Get<WaitLeaf>("inner").Services, Has.Length.EqualTo(1));
    }

    [Test]
    public void ConvertedActionsKeepTheirChainAndMatchingLinks() {
      var d = new DocumentBuilder(BotDocumentKind.HFSM);
      d.State("a", true);
      d.Asset<RequiredAction>("RequiredAction", graph: "a");
      d.Link("OnUpdate a", BotSlots.Next, "RequiredAction");
      d.Variable("V", BotVariableScope.Constant, AIConfig.EValueType.Int);
      d.Feed("V", "RequiredAction", "Value");
      BotTree.Convert(d.Document, (AssetNode)d.Document.FindNode("RequiredAction"), new SayAction());
      Assert.That(d.Document.FindNode("RequiredAction").Name, Is.EqualTo("SayAction"));
      Assert.That(d.Document.Links.Count(l => l.To == "RequiredAction"), Is.EqualTo(1), "only the chain");
      d.CompileWithoutErrors();
    }

    [Test]
    public void ChoicesDependOnTheGraph() {
      var d = Tree();
      d.Variable("Go", BotVariableScope.Event);
      d.Variable("V", BotVariableScope.Blackboard, AIConfig.EValueType.Int);
      string[] Names(string graph) => BotNodeChoice.For(d.Document, graph).Select(c => c.Name).ToArray();
      Assert.That(Names(BotGraphs.Root), Does.Contain("BTSequence").And.Contain("WaitLeaf").And.Contain("Shared Tree").And.Contain("V"));
      Assert.That(Names(BotGraphs.Root), Does.Not.Contain("BTRoot").And.Not.Contain("State").And.Not.Contain("Go").And.Not.Contain("BTCooldown"));
      Assert.That(Names("inner"), Does.Contain("BTCooldown").And.Contain("DebugService").And.Not.Contain("BTRoot").And.Not.Contain("WaitLeaf"));
      foreach (var graph in new[] { BotGraphs.Root, "inner" }) {
        Assert.That(BotNodeChoice.For(d.Document, graph).All(c => BotSlotRules.BelongsIn(d.Document, graph, c.Create())));
      }
      var conversions = BotNodeChoice.Conversions(new BTSequence()).Select(c => c.Name).ToList();
      Assert.That(conversions, Does.Contain("BTSelector").And.Contain("WaitLeaf").And.Not.Contain("BTSequence").And.Not.Contain("BTCooldown"));
    }

    [Test]
    public void ALinkDroppedOnAnEmptyPlaceFindsItsSlot() {
      var d = Tree();
      string Slot(BotNode added, string other, string slot, bool isOutput) => BotSlotRules.FindSlot(d.Document, added, other, slot, isOutput);
      Assert.That(Slot(new AssetNode { Asset = new WaitLeaf() }, "inner", BotSlots.Children, true), Is.EqualTo(BotSlots.In));
      Assert.That(Slot(new AssetNode { Asset = new BTSequence() }, "left", BotSlots.In, false), Is.EqualTo(BotSlots.Children));
      Assert.That(Slot(new AssetNode { Asset = new WaitLeaf() }, "left", BotSlots.In, false), Is.Null);
      Assert.That(Slot(new AssetNode { Asset = new BTCooldown() }, "left", BotSlots.Decorators, true), Is.EqualTo(BotSlots.In));
      Assert.That(Slot(new AssetNode { Asset = new BTCooldown() }, "left", BotSlots.Services, true), Is.Null);
    }
  }
}
