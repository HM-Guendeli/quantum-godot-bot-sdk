namespace Quantum.Tests {
  using System.Linq;
  using Photon.Deterministic;
  using Assert = NUnit.Framework.Assert;

  /// <summary>The behaviour tree of the Bot SDK, on assets as its compiler makes them.</summary>
  public unsafe class BtTests {
    static BTRoot Root(BotWorld w, BTNode child, int nodes, int data) => w.Add<BTRoot>(r => (r.Child, r.NodesAmount, r.NodeDataAmount) = (child, nodes, data));

    static void Set(BotWorld w, string key, int value) => w.Frame.Unsafe.GetPointer<AIBlackboardComponent>(w.Bot)->Set(w.Frame, key, value);

    static void SetAndReact(BotWorld w, string key, int value) {
      var f = w.Frame;
      var blackboard = f.Unsafe.GetPointer<AIBlackboardComponent>(w.Bot);
      var agent = f.Unsafe.GetPointer<BTAgent>(w.Bot);
      var btParams = new BTParams();
      btParams.SetDefaultParams((FrameThreadSafe)f, agent, w.Bot, blackboard);
      var context = new AIContext();
      blackboard->Set(f, key, value)->TriggerDecorators(btParams, ref context);
    }

    [Test]
    public void SequenceStopsAtAFailureAndSelectorAtASuccess() {
      using var w = new BotWorld();
      var sequence = w.Add<BTSequence>(s => (s.Id, s.CurrentChildIndex, s.Children) = (2, BotWorld.Data(1),
        BotWorld.Children(w.Leaf(3, "a", BTStatus.Success), w.Leaf(4, "b", BTStatus.Failure), w.Leaf(5, "never", BTStatus.Success))));
      var selector = w.Add<BTSelector>(s => (s.Id, s.CurrentChildIndex, s.Children) = (1, BotWorld.Data(0),
        BotWorld.Children(sequence, w.Leaf(6, "c", BTStatus.Success), w.Leaf(7, "never", BTStatus.Success))));
      w.Start(bt: Root(w, selector, 8, 2));
      w.Step();
      Assert.That(w.LogText, Is.EqualTo("a b c"));
    }

    [Test]
    public void WaitLeafRunsForItsDuration() {
      using var w = new BotWorld();
      var wait = w.Add<WaitLeaf>(l => (l.Id, l.Duration, l.EndTimeIndex) = (2, FP._0_50, BotWorld.Data(1)));
      var sequence = w.Add<BTSequence>(s => (s.Id, s.CurrentChildIndex, s.Children) = (1, BotWorld.Data(0), BotWorld.Children(wait, w.Leaf(3, "done", BTStatus.Running))));
      w.Start(bt: Root(w, sequence, 4, 2));
      var ticks = 0;
      for (; w.Log.Count == 0 && ticks < 100; ++ticks) {
        w.Step();
      }
      Assert.That(ticks, Is.EqualTo(BotWorld.Fps / 2).Within(2));
    }

    [TestCase(false, 3)]
    [TestCase(true, 4)]
    public void ServiceRunsAtItsInterval(bool runOnEnter, int expected) {
      using var w = new BotWorld();
      var service = w.Add<LogService>(s => (s.World, s.Label, s.IntervalInSec, s.RunOnEnter) = (w, "service", 1, runOnEnter));
      var sequence = w.Add<BTSequence>(s => (s.Id, s.CurrentChildIndex, s.Children, s.Services) = (1, BotWorld.Data(0),
        BotWorld.Children(w.Leaf(2, "leaf", BTStatus.Running)), new AssetRef<BTService>[] { service }));
      w.Start(bt: Root(w, sequence, 3, 1));
      w.Step(BotWorld.Fps * 3 + BotWorld.Fps / 2);
      Assert.That(w.Log.Count(l => l == "service"), Is.EqualTo(expected));
    }

    [Test]
    public void ReactiveDecoratorAbortsItsRunningBranch() {
      using var w = new BotWorld();
      var compare = w.Add<BTBlackboardCompare>(d => {
        (d.Id, d.Child, d.AbortType) = (2, w.Leaf(3, "attack", BTStatus.Running), BTAbort.Self);
        (d.BlackboardKeyA.Key, d.BlackboardKeyB.Key) = ("Health", "Danger");
      });
      var selector = w.Add<BTSelector>(s => (s.Id, s.CurrentChildIndex, s.Children) = (1, BotWorld.Data(0), BotWorld.Children(compare, w.Leaf(4, "flee", BTStatus.Running))));
      w.Start(w.Blackboard(("Health", 5), ("Danger", 1)), bt: Root(w, selector, 5, 1));
      w.Step(2);
      Assert.That(w.LogText, Is.EqualTo("attack attack"));
      SetAndReact(w, "Danger", 9);
      w.Step(2);
      Assert.That(w.Log.Last(), Is.EqualTo("flee"));
    }

    [TestCase(false, "attack")]
    [TestCase(true, "flee")]
    public void OnlyDynamicCompositesCheckTheirDecoratorsEveryTick(bool dynamic, string expected) {
      using var w = new BotWorld();
      var attack = w.Add<BTSequence>(s => (s.Id, s.CurrentChildIndex, s.Children, s.IsDynamic) = (3, BotWorld.Data(1), BotWorld.Children(w.Leaf(4, "attack", BTStatus.Running)), dynamic));
      var armed = w.Add<BlackboardFlag>(d => (d.Id, d.Child, d.Key) = (2, attack, "Armed"));
      attack.TopmostDecorator = dynamic ? armed : default(AssetRef<BTNode>);
      var selector = w.Add<BTSelector>(s => (s.Id, s.CurrentChildIndex, s.Children) = (1, BotWorld.Data(0), BotWorld.Children(armed, w.Leaf(5, "flee", BTStatus.Running))));
      w.Start(w.Blackboard(("Armed", 1)), bt: Root(w, selector, 6, 2));
      w.Step(2);
      Assert.That(w.Log.Last(), Is.EqualTo("attack"));
      Set(w, "Armed", 0);
      w.Step(3);
      Assert.That(w.Log.Last(), Is.EqualTo(expected));
    }

    [Test]
    public void CooldownBlocksItsBranch() {
      using var w = new BotWorld();
      var cooldown = w.Add<BTCooldown>(d => (d.Id, d.Child, d.CooldownTime, d.StartTimeIndex) = (2, w.Leaf(3, "shoot", BTStatus.Success), 1, BotWorld.Data(1)));
      var selector = w.Add<BTSelector>(s => (s.Id, s.CurrentChildIndex, s.Children) = (1, BotWorld.Data(0), BotWorld.Children(cooldown, w.Leaf(4, "wait", BTStatus.Success))));
      w.Start(bt: Root(w, selector, 5, 2));
      w.Step(BotWorld.Fps * 5 / 2);
      Assert.That(w.Log.Count(l => l == "shoot"), Is.EqualTo(3));
      Assert.That(w.Log.Count(l => l == "wait"), Is.GreaterThan(BotWorld.Fps));
    }
  }
}
