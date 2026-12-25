namespace Quantum.Tests {
  using System.Linq;
  using Photon.Deterministic;
  using Quantum.BotSDK.Editor;
  using Assert = NUnit.Framework.Assert;

  public class UtCompilerTests {
    [Test]
    public void ConsiderationsAreNestedAndTheMutedOnesLeftOut() {
      var d = new DocumentBuilder(BotDocumentKind.UT);
      foreach (var id in new[] { "top", "a", "b", "muted", "deep" }) {
        d.Add(new ConsiderationNode { BaseScore = 1, MomentumAmount = 5, MomentumDecay = 2 }, id);
      }
      d.Document.FindNode("muted").Muted = true;
      foreach (var (from, to) in new[] { ("top", "b"), ("top", "muted"), ("top", "a"), ("a", "deep") }) {
        d.Link(from, BotSlots.Next, to);
      }
      var result = d.CompileWithoutErrors();
      Assert.That(result.Ids(((UTRoot)result.Root).ConsiderationsRefs), Is.EqualTo(new[] { "top" }));
      Assert.That(result.Ids(result.Get<Consideration>("top").NextConsiderationsRefs), Is.EqualTo(new[] { "b", "a" }));
      Assert.That(new[] { "top", "b", "deep" }.Select(n => (int)result.Get<Consideration>(n).Depth), Is.EqualTo(new[] { 1, 2, 3 }));
      Assert.That(result.Get<Consideration>("a").MomentumData.Value == 5);
      Assert.That(result.Assets.Select(a => a.Asset).OfType<Consideration>().Count(), Is.EqualTo(4));
    }

    [Test]
    public void ConsiderationGetsItsFunctionsCurvesAndActions() {
      var d = new DocumentBuilder(BotDocumentKind.UT);
      d.Add(new ConsiderationNode(), "c");
      d.Asset<Seven>("rank", graph: "c" + BotGraphs.Rank);
      d.Asset<Yes>("commitment", graph: "c" + BotGraphs.Commitment);
      d.Link("rank", BotSlots.Result, "c", BotSlots.Rank);
      d.Link("commitment", BotSlots.Result, "c", BotSlots.Commitment);
      foreach (var id in new[] { "curve", "mutedCurve" }) {
        d.Asset<ResponseCurve>(id, c => c.Curve.Keys = new[] {
          new FPAnimationCurve.Keyframe { Time = 0, Value = 0, OutTangent = 2 },
          new FPAnimationCurve.Keyframe { Time = 2, Value = 4, InTangent = 2 },
        }, "c" + BotGraphs.Curves);
      }
      d.Document.FindNode("mutedCurve").Muted = true;
      d.Asset<SayAction>("say", a => a.Text = "hello", "c" + BotGraphs.Actions);
      d.Link("c", BotSlots.OnUpdate, "say");
      var result = d.CompileWithoutErrors();
      var consideration = result.Get<Consideration>("c");
      Assert.That(consideration.RankRef.Id, Is.EqualTo(result.Get<Seven>("rank").Guid));
      Assert.That(consideration.CommitmentRef.Id, Is.EqualTo(result.Get<Yes>("commitment").Guid));
      Assert.That(result.Ids(consideration.ResponseCurvePacks.Select(p => p.ResponseCurveRef)), Is.EqualTo(new[] { "curve" }));
      Assert.That(result.Ids(consideration.OnUpdateActionsRefs), Is.EqualTo(new[] { "say" }));

      // The curve had only keys: a straight line from (0, 0) to (2, 4).
      var curve = result.Get<ResponseCurve>("curve").Curve;
      Assert.That(curve.Samples, Has.Length.EqualTo(33));
      Assert.That(curve.Samples.Select(s => s.AsFloat), Is.EqualTo(Enumerable.Range(0, 33).Select(i => i / 8f)).Within(0.001f));
      Assert.That(((AssetNode)d.Document.FindNode("curve")).Asset is ResponseCurve { Curve.Samples: null }, "the compiler does not change the document");
    }

    [Test]
    public void MistakesAreErrorsOfTheirNode() {
      new DocumentBuilder(BotDocumentKind.UT).AssertError("", "no consideration");

      var wrongRank = new DocumentBuilder(BotDocumentKind.UT);
      wrongRank.Add(new ConsiderationNode(), "c");
      wrongRank.Asset<Yes>("yes");
      wrongRank.Link("yes", BotSlots.Result, "c", BotSlots.Rank);
      wrongRank.AssertError("c", "returns Int32");

      var loop = new DocumentBuilder(BotDocumentKind.UT);
      foreach (var id in new[] { "top", "a" }) {
        loop.Add(new ConsiderationNode(), id);
      }
      loop.Link("top", BotSlots.Next, "a");
      loop.Link("a", BotSlots.Next, "a");
      loop.AssertError("a", "several parents");
    }
  }
}
