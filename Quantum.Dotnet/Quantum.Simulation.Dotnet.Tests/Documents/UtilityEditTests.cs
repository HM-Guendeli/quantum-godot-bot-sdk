namespace Quantum.Tests {
  using System.Linq;
  using Quantum.BotSDK.Editor;
  using Assert = NUnit.Framework.Assert;

  /// <summary>The changes and rules of the visual editor for utility theory.</summary>
  public class UtilityEditTests {
    static readonly string[] Graphs = { BotGraphs.Actions, BotGraphs.Rank, BotGraphs.Commitment, BotGraphs.Curves };

    /// <summary>a > b, both with an action, a rank and a curve.</summary>
    static DocumentBuilder Utility() {
      var d = new DocumentBuilder(BotDocumentKind.UT);
      foreach (var id in new[] { "a", "b", "c" }) {
        d.Add(new ConsiderationNode(), id);
        d.Asset<SayAction>("say " + id, graph: id + BotGraphs.Actions);
        d.Link(id, BotSlots.OnEnter, "say " + id);
        d.Asset<Seven>("rank " + id, graph: id + BotGraphs.Rank);
        d.Link("rank " + id, BotSlots.Result, id, BotSlots.Rank);
        var curve = BotNodeChoice.For(d.Document, id + BotGraphs.Curves).Single(c => c.Name == "Response Curve").Create();
        d.Add(curve, "curve " + id, id + BotGraphs.Curves);
      }
      BotEdits.Connect(d.Document, "a", BotSlots.Next, "b", BotSlots.In);
      return d;
    }

    [Test]
    public void AConsiderationHasSeveralNestedOnesButOneParent() {
      var d = Utility();
      BotEdits.Connect(d.Document, "a", BotSlots.Next, "c", BotSlots.In);
      Assert.That(d.Document.Links.Count(l => l.From == "a" && l.FromSlot == BotSlots.Next), Is.EqualTo(2));
      Assert.That(BotSlotRules.CanConnect(d.Document, "b", BotSlots.Next, "a", BotSlots.In), Is.False, "a loop");
      Assert.That(BotSlotRules.CanConnect(d.Document, "b", BotSlots.Next, "c", BotSlots.In));
      BotEdits.Connect(d.Document, "b", BotSlots.Next, "c", BotSlots.In);
      Assert.That(d.Document.Links.Where(l => l.To == "c" && l.ToSlot == BotSlots.In).Select(l => l.From), Is.EqualTo(new[] { "b" }));
      Assert.That(d.CompileWithoutErrors().Get<Consideration>("c").Depth, Is.EqualTo(3));
    }

    [Test]
    public void RankAndCommitmentTakeOneFunctionOfTheirType() {
      var d = Utility();
      d.Asset<Yes>("yes", graph: "a/Rank");
      d.Asset<Seven>("other", graph: "a/Rank");
      d.Variable("V", BotVariableScope.Constant, AIConfig.EValueType.Int);
      d.Add(new VariableNode { Variable = "V" }, "v", "a/Rank");
      bool Can(string from, string slot) => BotSlotRules.CanConnect(d.Document, from, BotSlotRules.Outputs(d.Document, d.Document.FindNode(from)).First(), "a", slot);
      Assert.That(Can("other", BotSlots.Rank));
      Assert.That(Can("other", BotSlots.Commitment), Is.False);
      Assert.That(Can("yes", BotSlots.Commitment));
      Assert.That(Can("yes", BotSlots.Rank), Is.False);
      Assert.That(Can("v", BotSlots.Rank), Is.False);
      BotEdits.Connect(d.Document, "other", BotSlots.Result, "a", BotSlots.Rank);
      Assert.That(BotEdits.Source(d.Document, "a", BotSlots.Rank).Id, Is.EqualTo("other"));
      Assert.That(d.Document.Links.Count(l => l.To == "a" && l.ToSlot == BotSlots.Rank), Is.EqualTo(1));
    }

    [Test]
    public void ACopyBringsTheFourInnerGraphs() {
      var d = Utility();
      var pasted = BotEdits.Paste(d.Document, BotEdits.Copy(d.Document, new[] { "a", "b" }), BotGraphs.Root, 10, 10);
      Assert.That(pasted, Has.Count.EqualTo(2));
      foreach (var id in pasted) {
        Assert.That(d.Document.Nodes.Where(n => BotEdits.Owner(n.Graph) == id).Select(n => n.Graph[id.Length..]), Is.EquivalentTo(new[] { "/Actions", "/Rank", "/Curves" }));
      }
      var result = d.CompileWithoutErrors();
      Assert.That(result.Assets.Select(a => a.Asset).OfType<Consideration>().All(c => c.RankRef.IsValid && c.ResponseCurvePacks.Length == 1 && c.OnEnterActionsRefs.Length == 1));
      BotEdits.Delete(d.Document, pasted.Concat(new[] { "a", "b" }));
      Assert.That(d.Document.Nodes.Select(n => n.Id), Is.EqualTo(new[] { "c", "say c", "rank c", "curve c" }));
    }

    [Test]
    public void ChoicesDependOnTheGraph() {
      var d = Utility();
      string[] Names(string graph) => BotNodeChoice.For(d.Document, graph).Select(c => c.Name).ToArray();
      Assert.That(Names(BotGraphs.Root), Is.EqualTo(new[] { "Consideration" }));
      Assert.That(Names("a/Actions"), Does.Contain("DebugAction").And.Contain("AIFunctionAND").And.Not.Contain("Response Curve"));
      Assert.That(Names("a/Rank"), Does.Contain("AIFunctionAND").And.Not.Contain("DebugAction"));
      Assert.That(Names("a/Curves"), Does.Contain("Response Curve").And.Not.Contain("ResponseCurve").And.Not.Contain("DebugAction"));
      foreach (var graph in Graphs.Select(g => "a" + g).Append(BotGraphs.Root)) {
        Assert.That(BotNodeChoice.For(d.Document, graph).All(c => BotSlotRules.BelongsIn(d.Document, graph, c.Create())), graph);
      }
      Assert.That(BotNodeChoice.Conversions(new ResponseCurve()), Is.Empty);
    }

    [Test]
    public void EachInnerGraphHasItsOwnEntry() {
      var node = new ConsiderationNode { Id = "a" };
      for (var i = 0; i < 3; ++i) {
        BotEdits.SetEntry(node, "a" + Graphs[i], i, i + 10);
      }
      Assert.That(Graphs.Select(g => BotEdits.Entry(node, "a" + g)), Is.EqualTo(new (int, int)?[] { (0, 10), (1, 11), (2, 12), null }));
    }

    [Test]
    public void CurveKeysSurviveTheWayToTheAssetAndBack() {
      var keys = new[] { new BotCurveKey(0, 1, 0, float.PositiveInfinity), new BotCurveKey(0.5f, 0.25f, -1, 2), new BotCurveKey(2, 0, 0, 0) };
      var curve = BotCurves.Create(keys, BotCurves.ClampForever, BotCurves.ClampForever);
      Assert.That(BotCurves.KeysOf(curve), Is.EqualTo(keys));
      Assert.That(curve.Samples[7].AsFloat, Is.EqualTo(1), "a step keeps its value to the next key");
      Assert.That(curve.Samples[8].AsFloat, Is.EqualTo(0.25f));
    }

    [Test]
    public void ACurveThatEndsAtZeroIsAnError() {
      var d = Utility();
      ((ResponseCurve)((AssetNode)d.Document.FindNode("curve a")).Asset).Curve = BotCurves.Create(new[] { new BotCurveKey(0, 1, 0, 0) }, 8, 8);
      d.AssertError("curve a", "must not end at 0");
    }
  }
}
