namespace Quantum.Tests {
  using System;
  using System.Linq;
  using Photon.Deterministic;
  using Assert = NUnit.Framework.Assert;

  /// <summary>The utility theory agent of the Bot SDK, and the blackboard and component handling all agents share.</summary>
  public unsafe class UtTests {
    static Consideration Consider(BotWorld w, string name, FP score, Action<Consideration> init = null) => w.Add<Consideration>(c => {
      (c.Label, c.CircuitId, c.Depth, c.BaseScore, c.OnUpdateActionsRefs) = (name, name, 1, score, w.Write(name));
      init?.Invoke(c);
    });

    static UTRoot Root(BotWorld w, params Consideration[] all) => w.Add<UTRoot>(r => r.ConsiderationsRefs = Array.ConvertAll(all, c => (AssetRef<Consideration>)c));

    [Test]
    public void HighestScoreWins() {
      using var w = new BotWorld();
      w.Start(ut: Root(w, Consider(w, "low", FP._0_10), Consider(w, "high", FP._0_50), Consider(w, "middle", FP._0_25)));
      w.Step(2);
      Assert.That(w.LogText, Is.EqualTo("high high"));
    }

    [Test]
    public void ResponseCurveMakesTheScore() {
      using var w = new BotWorld();
      var input = w.Add<InputFunction>(f => f.Value = FP._0_75);
      var curve = w.Add<ResponseCurve>(c => {
        c.Input = new AIParamFP { Source = AIParamSource.Function, FunctionRef = input };
        c.Curve = new FPAnimationCurve { StartTime = 0, EndTime = 1, Resolution = 1, Samples = new[] { FP._0, FP._1 }, Keys = Array.Empty<FPAnimationCurve.Keyframe>() };
      });
      w.Start(ut: Root(w, Consider(w, "base", FP._0_50), Consider(w, "curve", 0, c => c.ResponseCurvePacks = new[] { new ResponseCurvePack { ResponseCurveRef = curve } })));
      w.Step();
      Assert.That(w.LogText, Is.EqualTo("curve"));
    }

    [Test]
    public void HigherRankWinsOverScore() {
      using var w = new BotWorld();
      var urgent = Consider(w, "urgent", FP._0_10, c => c.RankRef = w.Add<BlackboardRank>(r => r.Key = "Rank"));
      w.Start(w.Blackboard(("Rank", 0)), ut: Root(w, urgent, Consider(w, "normal", 1)));
      w.Step();
      w.Frame.Unsafe.GetPointer<AIBlackboardComponent>(w.Bot)->Set(w.Frame, "Rank", 1);
      w.Step();
      Assert.That(w.LogText, Is.EqualTo("normal urgent"));
    }

    [Test]
    public void CooldownLeavesTheOthersATurn() {
      using var w = new BotWorld();
      w.Start(ut: Root(w, Consider(w, "spell", 1, c => c.Cooldown = 1), Consider(w, "idle", FP._0_10)));
      w.Step(BotWorld.Fps * 5 / 2);
      Assert.That(w.Log.Count(l => l == "spell"), Is.EqualTo(3));
    }

    [Test]
    public void MomentumKeepsTheChoiceUntilItDecays() {
      using var w = new BotWorld();
      var sticky = Consider(w, "sticky", FP._0_10, c => {
        c.RankRef = w.Add<BlackboardRank>(r => r.Key = "Rank");
        c.MomentumData = new UTMomentumData { Value = 3, DecayAmount = 1 };
      });
      w.Start(w.Blackboard(("Rank", 1)), ut: Root(w, sticky, Consider(w, "normal", 1)));
      w.Step();
      w.Frame.Unsafe.GetPointer<AIBlackboardComponent>(w.Bot)->Set(w.Frame, "Rank", 0);
      w.Step(BotWorld.Fps);
      Assert.That(w.Log.Last(), Is.EqualTo("sticky"), "momentum outranks the better score");
      w.Step(BotWorld.Fps * 4);
      Assert.That(w.Log.Last(), Is.EqualTo("normal"));
    }

    [Test]
    public void NestedConsiderationsRunBelowTheirParent() {
      using var w = new BotWorld();
      var child = Consider(w, "child", FP._0_50, c => c.Depth = 2);
      var parent = Consider(w, "parent", 1, c => c.NextConsiderationsRefs = new AssetRef<Consideration>[] { Consider(w, "other", FP._0_10, o => o.Depth = 2), child });
      w.Start(ut: Root(w, parent));
      w.Step();
      Assert.That(w.LogText, Is.EqualTo("parent child"));
    }

    [Test]
    public void BlackboardStartsWithItsInitialValuesAndRemovalFreesTheAgents() {
      using var w = new BotWorld();
      var leaf = w.Leaf(1, "leaf", BTStatus.Running);
      var tree = w.Add<BTRoot>(r => (r.Child, r.NodesAmount, r.NodeDataAmount) = (leaf, 2, 0));
      w.Start(w.Blackboard(("Ammo", 7), ("Lives", 3)), bt: tree, ut: Root(w, Consider(w, "idle", 1)));
      w.Step(3);
      var blackboard = w.Frame.Get<AIBlackboardComponent>(w.Bot);
      Assert.That(blackboard.GetInteger(w.Frame, "Ammo"), Is.EqualTo(7));
      Assert.That(blackboard.GetInteger(w.Frame, "Lives"), Is.EqualTo(3));
      Assert.That(w.Frame.Destroy(w.Bot));
      w.Step();
      Assert.That(w.Frame.ComponentCount<BTAgent>() + w.Frame.ComponentCount<UTAgent>() + w.Frame.ComponentCount<AIBlackboardComponent>(), Is.Zero);
    }
  }

  public sealed class InputFunction : AIFunction<FP> {
    public FP Value;

    public override FP Execute(Frame frame, EntityRef entity, ref AIContext aiContext) => Value;
  }
}
