namespace Quantum.Tests {
  using System;
  using Photon.Deterministic;
  using Assert = NUnit.Framework.Assert;

  /// <summary>The state machine of the Bot SDK, on assets as its compiler makes them.</summary>
  public unsafe class HfsmTests {
    static HFSMState State(BotWorld w, string name, byte index, Action<HFSMState> init = null) => w.Add<HFSMState>(s => {
      s.Label = name;
      s.Index = index;
      s.OnEnterLinks = w.Write("+" + name);
      s.OnUpdateLinks = w.Write(name);
      s.OnExitLinks = w.Write("-" + name);
      init?.Invoke(s);
    });

    static HFSMTransition To(HFSMState state, HFSMDecision decision = null, int eventKey = 0) => new() { Id = state.Label, StateLink = state, DecisionLink = decision, EventKey = eventKey };

    static HFSMRoot Root(BotWorld w, string[] events, params HFSMState[] states) => w.Add<HFSMRoot>(r => {
      r.StatesLinks = Array.ConvertAll(states, s => (AssetRef<HFSMState>)s);
      r.EventsNames = events;
    });

    static string Current(BotWorld w) => w.Frame.FindAsset(w.Frame.Get<HFSMAgent>(w.Bot).Data.CurrentState).Label;

    static void Trigger(BotWorld w, string name) => HFSMManager.TriggerEvent(w.Frame, w.Bot, name);

    [Test]
    public void ActionsRunInOrderAndTheTimerEndsTheState() {
      using var w = new BotWorld();
      var b = State(w, "B", 1);
      var timer = w.Add<TimerDecision>(d => d.TimeToTrueState = FP._0_50);
      var a = State(w, "A", 0, s => s.Transitions = new[] { To(b, timer) });
      w.Start(hfsm: Root(w, Array.Empty<string>(), a, b));
      Assert.That(w.LogText, Is.EqualTo("+A"));
      w.Step(2);
      Assert.That(w.LogText, Is.EqualTo("+A A A"));
      var ticks = 2;
      for (; Current(w) == "A" && ticks < 100; ++ticks) {
        w.Step();
      }
      Assert.That(ticks, Is.EqualTo(BotWorld.Fps / 2).Within(1));
      Assert.That(w.LogText, Does.EndWith("A -A +B"));
    }

    [Test]
    public void EventsTriggerOnlyTheirTransition() {
      using var w = new BotWorld();
      var b = State(w, "B", 1);
      var c = State(w, "C", 2);
      var a = State(w, "A", 0, s => s.Transitions = new[] { To(b, eventKey: 1), To(c, eventKey: 2) });
      w.Start(hfsm: Root(w, new[] { "First", "Second" }, a, b, c));
      w.Step(3);
      Assert.That(Current(w), Is.EqualTo("A"), "an event transition needs its event");
      Trigger(w, "Second");
      Assert.That(Current(w), Is.EqualTo("C"));
      Trigger(w, "First");
      Assert.That(Current(w), Is.EqualTo("C"));
    }

    [Test]
    public void FirstTransitionThatPassesWins() {
      using var w = new BotWorld();
      var b = State(w, "B", 1);
      var c = State(w, "C", 2);
      var never = w.Add<HFSMNotDecision>(d => d.Decisions = new AssetRef<HFSMDecision>[] { w.Add<TrueDecision>() });
      var a = State(w, "A", 0, s => s.Transitions = new[] { To(b, never), To(c, w.Add<TrueDecision>()), To(b) });
      w.Start(hfsm: Root(w, Array.Empty<string>(), a, b, c));
      w.Step();
      Assert.That(Current(w), Is.EqualTo("C"));
    }

    [Test]
    public void TransitionSetsAreFollowed() {
      using var w = new BotWorld();
      var b = State(w, "B", 1);
      var set = w.Add<HFSMTransitionSet>(s => s.Transitions = new[] { To(b, eventKey: 1) });
      var a = State(w, "A", 0, s => s.Transitions = new[] { new HFSMTransition { Id = "set", EventKey = 1, TransitionSetLink = set } });
      w.Start(hfsm: Root(w, new[] { "Go" }, a, b));
      w.Step();
      Assert.That(Current(w), Is.EqualTo("A"));
      Trigger(w, "Go");
      Assert.That(Current(w), Is.EqualTo("B"));
    }

    /// <summary>P has the children A and B (event Next); Leave and Return switch between P and X.</summary>
    static void StartHierarchy(BotWorld w, bool history) {
      HFSMState b = null, x = null;
      var p = State(w, "P", 0);
      x = State(w, "X", 1, s => s.Transitions = new[] { To(p, eventKey: 3) });
      b = State(w, "B", 3, s => (s.ParentLink, s.Level) = (p, 1));
      var a = State(w, "A", 2, s => (s.ParentLink, s.Level, s.Transitions) = (p, 1, new[] { To(b, eventKey: 2) }));
      p.ChildrenLinks = new AssetRef<HFSMState>[] { a, b };
      p.Transitions = new[] { To(x, eventKey: 1) };
      w.Start(hfsm: Root(w, new[] { "Leave", "Next", "Return" }, p, x), history: history);
    }

    [Test]
    public void ChildStatesRunInsideTheirParent() {
      using var w = new BotWorld();
      StartHierarchy(w, false);
      w.Step();
      Trigger(w, "Next");
      Trigger(w, "Leave");
      Assert.That(w.LogText, Is.EqualTo("+P +A P A -A +B -B -P +X"));
    }

    [TestCase(false, "A")]
    [TestCase(true, "B")]
    public void HistoryReturnsToTheLastChild(bool history, string expected) {
      using var w = new BotWorld();
      StartHierarchy(w, history);
      Trigger(w, "Next");
      Trigger(w, "Leave");
      Trigger(w, "Return");
      Assert.That(Current(w), Is.EqualTo(expected));
    }
  }
}
