namespace Quantum.Tests {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using Photon.Deterministic;
  using Quantum.BotSDK;
  using Quantum.BotSDK.Editor;
  using Assert = NUnit.Framework.Assert;

  /// <summary>What the debugger records of an agent, and where the graph editor shows it.</summary>
  public sealed unsafe class DebuggerTests {
    BotWorld _world;
    BotDebugRecorder _recorder;

    [SetUp]
    public void SetUp() => (_world, _recorder) = (new BotWorld(), new BotDebugRecorder());

    [TearDown]
    public void TearDown() {
      _recorder.Dispose();
      _world.Dispose();
    }

    void Step(int ticks = 1) {
      for (var i = 0; i < ticks; ++i) {
        _world.Step();
        _recorder.FrameSimulated(0, _world.Frame);
      }
    }

    void SelectOnly() => _recorder.Select(_recorder.ListAgents(0, _world.Frame).Single().Key);

    BotDebugState State => _recorder.Read(_world.Frame);

    BotDebugNode Node(string id) => State.Nodes.SingleOrDefault(n => n.Id == id);

    static BotLive Live(BotDebugState state, BotDocument agent, BotDocument open, params BotDocument[] others) {
      return new BotLive(state, agent, open, id => others.Append(agent).Append(open).FirstOrDefault(d => d.Id == id));
    }

    [Test]
    public void TheSelectedAgentIsRecordedAndNoOther() {
      _world.Start(bt: _world.Add<BTRoot>(r => {
        r.NodesAmount = 2;
        r.Child = Named(_world.Leaf(1, "A", BTStatus.Running), "leaf");
      }));
      Step();
      Assert.That(State, Is.Null, "nothing is selected");
      SelectOnly();
      Step();
      Assert.That(Node("leaf").Status, Is.EqualTo(BotDebugStatus.Active));
      _recorder.Select(_recorder.Selected.Value with { Entity = new EntityRef { Index = 900, Version = 1 } });
      Step();
      Assert.That(State.IsAlive, Is.False);
      Assert.That(State.Nodes, Is.Empty);
    }

    static T Named<T>(T asset, string id) where T : BotSDKAsset {
      asset.CircuitId = id;
      return asset;
    }

    [Test]
    public void ATreeShowsWhatRunsAndWhatFailed() {
      var blackboard = _world.Blackboard(("Go", 0));
      var first = Named(_world.Leaf(3, "First", BTStatus.Success), "first");
      var blocked = Named(_world.Add<BlackboardFlag>(d => (d.Id, d.Key, d.Child) = (2, "Go", first)), "flag");
      var second = Named(_world.Leaf(4, "Second", BTStatus.Running), "second");
      var selector = Named(_world.Add<BTSelector>(s => {
        (s.Id, s.Children, s.CurrentChildIndex) = (1, BotWorld.Children(blocked, second), BotWorld.Data(0));
      }), "selector");
      _world.Start(blackboard, bt: _world.Add<BTRoot>(r => (r.NodesAmount, r.NodeDataAmount, r.Child) = (5, 1, selector)));
      Step();
      SelectOnly();
      Assert.That(Node("second").Status, Is.EqualTo(BotDebugStatus.Active), "the tree is read from the frame, also when the agent is selected late");
      Assert.That(Node("selector").Status, Is.EqualTo(BotDebugStatus.Active));
      Assert.That(Node("flag").Status, Is.EqualTo(BotDebugStatus.Failure));
      Assert.That(Node("first"), Is.Null);
      Assert.That(State.Blackboard, Is.EqualTo(new[] { ("Go", "0") }));
    }

    [Test]
    public void ATreeThatFailsInEachFrameShowsWhatFailed() {
      var blackboard = _world.Blackboard(("Go", 0));
      var leaf = Named(_world.Leaf(2, "Leaf", BTStatus.Running), "leaf");
      var flag = Named(_world.Add<BlackboardFlag>(d => (d.Id, d.Key, d.Child) = (1, "Go", leaf)), "flag");
      _world.Start(blackboard, bt: _world.Add<BTRoot>(r => (r.NodesAmount, r.Child) = (3, flag)));
      SelectOnly();
      for (var i = 0; i < 3; ++i) {
        Step();
        Assert.That((Node("flag").Status, Node("flag").Check), Is.EqualTo((BotDebugStatus.Failure, (bool?)false)));
      }
      _world.Frame.Unsafe.GetPointer<AIBlackboardComponent>(_world.Bot)->Set(_world.Frame, "Go", 1);
      Step();
      Assert.That((Node("flag").Status, Node("leaf").Status), Is.EqualTo((BotDebugStatus.Active, BotDebugStatus.Active)));
    }

    [Test]
    public void ChecksAreRecorded() {
      var blackboard = _world.Blackboard(("Go", 1));
      var leaf = Named(_world.Leaf(2, "Leaf", BTStatus.Running), "leaf");
      var flag = Named(_world.Add<BlackboardFlag>(d => (d.Id, d.Key, d.Child) = (1, "Go", leaf)), "flag");
      _world.Start(blackboard, bt: _world.Add<BTRoot>(r => (r.NodesAmount, r.Child) = (3, flag)));
      SelectOnly();
      Step();
      Assert.That(Node("flag").Check, Is.True);
    }

    [Test]
    public void LabelsAndEndedGames() {
      _world.Start(bt: _world.Add<BTRoot>(r => (r.NodesAmount, r.Child) = (2, _world.Leaf(1, "A", BTStatus.Running))));
      Assert.That(_recorder.ListAgents(0, _world.Frame).Single().Label, Is.Empty);
      BotSDKDebuggerSystem.AddToDebugger(_world.Frame, _world.Bot, _world.Frame.Get<BTAgent>(_world.Bot), "Team A/Guard");
      Step();
      Assert.That(_recorder.ListAgents(0, _world.Frame).Single().Label, Is.EqualTo("Team A/Guard"));
      Assert.That(_recorder.ListAgents(1, _world.Frame).Single().Label, Is.Empty, "a label belongs to one game");
      _recorder.Forget(0);
      Assert.That(_recorder.ListAgents(0, _world.Frame).Single().Label, Is.Empty);
      _world.Frame.Destroy(_world.Bot);
      Step();
      Assert.That(_recorder.ListAgents(0, _world.Frame), Is.Empty);
    }

    [Test]
    public void ConsiderationsShowRankScoreAndCooldown() {
      var blackboard = _world.Blackboard(("Rank", 5));
      var low = Named(_world.Add<Consideration>(c => (c.BaseScore, c.Depth) = (1, 1)), "low");
      var high = Named(_world.Add<Consideration>(c => (c.BaseScore, c.Depth, c.Cooldown, c.RankRef) = (FP._0_50, 1, 1, _world.Add<BlackboardRank>(r => r.Key = "Rank"))), "high");
      _world.Start(blackboard, ut: _world.Add<UTRoot>(r => r.ConsiderationsRefs = new AssetRef<Consideration>[] { low, high }));
      SelectOnly();
      Step();
      Assert.That(Node("high").Status, Is.EqualTo(BotDebugStatus.Active));
      Assert.That((Node("high").Rank, Node("high").Score), Is.EqualTo((5, 0.5f)));
      Assert.That(Node("high").Cooldown, Is.EqualTo(1f).Within(0.05f));
      Assert.That((Node("low").Rank, Node("low").Score), Is.EqualTo((0, (float?)null)), "its rank is too low, so nobody asks for its score");
      Step();
      Assert.That(Node("low").Status, Is.EqualTo(BotDebugStatus.Active), "the other one cools down");
      Assert.That(Node("high").Rank, Is.Null);
      Step(2 * BotWorld.Fps);
      Assert.That(_recorder.Selected, Is.Not.Null);
    }

    // ---- the samples ----

    /// <summary>Runs a level and gives each state of its agent to <paramref name="look"/> until that returns true.</summary>
    static void Watch<T>(Quantum.Testing.FrameEmulator emulator, int seconds, Func<BotDebugState, bool> look) where T : unmanaged, IComponent {
      using var recorder = new BotDebugRecorder();
      var component = ComponentTypeId.GetComponentIndex(typeof(T));
      for (var tick = 0; tick < seconds * 60; ++tick) {
        emulator.Step(1);
        recorder.FrameSimulated(0, emulator.Frame);
        recorder.Select(recorder.ListAgents(0, emulator.Frame).First(a => a.Key.Component == component).Key);
        if (look(recorder.Read(emulator.Frame))) {
          return;
        }
      }
      Assert.Fail("it did not happen in time");
    }

    [Test]
    public void TheStateMachineLightsUpItsDocument() {
      using var emulator = CollectorsTests.Create(null, CollectorsTests.HfsmBot);
      var document = DocumentFiles.Load("Collectors/AI/CollectorHFSM.tres");
      var states = new HashSet<string>();
      Watch<HFSMAgent>(emulator, 60, state => {
        var live = Live(state, document, document);
        var active = document.Nodes.Where(n => live.Of(n.Id)?.Status == BotDebugStatus.Active).ToList();
        Assert.That(active, Is.Not.Empty.And.All.InstanceOf<StateNode>());
        Assert.That(active.Count(n => n.Graph == BotGraphs.Root), Is.EqualTo(1), "one state is active in the document's own graph");
        states.UnionWith(active.Select(n => n.Id));
        if (state.Transitions.Count == 0) {
          return false;
        }
        var last = (TransitionNode)document.FindNode(state.Transitions[0]);
        Assert.That(live.AgeOf(last.Id), Is.Zero);
        return state.Transitions.Count == BotDebugState.TransitionCount && states.Count > 3;
      });
    }

    [Test]
    public void TheBehaviourTreeLightsUpItsDocument() {
      using var emulator = CollectorsTests.Create(null, CollectorsTests.BtBot);
      var document = DocumentFiles.Load("Collectors/AI/CollectorBT.tres");
      var leaves = new HashSet<string>();
      Watch<BTAgent>(emulator, 60, state => {
        var live = Live(state, document, document);
        foreach (var leaf in document.Nodes.Where(n => n is AssetNode { Asset: BTLeaf } && live.Of(n.Id)?.Status == BotDebugStatus.Active)) {
          Assert.That(live.Of(BotTree.ParentLink(document, leaf.Id).From)?.Status, Is.EqualTo(BotDebugStatus.Active), "what is above a running leaf runs");
          leaves.Add(leaf.Id);
        }
        Assert.That(state.Blackboard, Is.Not.Empty);
        return leaves.Count > 1 && document.Nodes.Any(n => n is AssetNode { Asset: BTService } && live.Of(n.Id)?.Progress != null);
      });
    }

    [Test]
    public void TheConsiderationsLightUpTheirDocument() {
      using var emulator = SpellcasterTests.Create();
      var document = DocumentFiles.Load("Spellcaster/AI/SpellcasterUT.tres");
      Assert.That(emulator.Frame, Is.Not.Null);
      SpellcasterTests.Send(emulator, SpellcasterTests.Soldier, 0, 15);
      Watch<UTAgent>(emulator, 30, state => {
        var live = Live(state, document, document);
        foreach (var node in document.Nodes.OfType<ConsiderationNode>().Where(n => live.Of(n.Id)?.Status == BotDebugStatus.Active)) {
          var curves = BotLive.CurvesOf(document, node.Id).ToList();
          Assert.That(curves.All(c => live.CurveOf(c.Id) != null), "all curves of a chosen consideration were looked at");
        }
        var nested = document.Nodes.OfType<ConsiderationNode>().Where(n => BotEdits.Source(document, n.Id, BotSlots.In) != null);
        return nested.Any(n => live.Of(n.Id)?.Status == BotDebugStatus.Active) && document.Nodes.OfType<ConsiderationNode>().Any(n => live.Of(n.Id)?.Cooldown > 0);
      });
    }

    [Test]
    public void ASharedTreeShowsTheUseThatRuns() {
      var inner = new BotDocument { Id = "inner", Kind = BotDocumentKind.BT };
      BotEdits.Add(inner, new RootNode { Id = "r" }, "", 0, 0);
      BotEdits.Add(inner, new AssetNode { Id = "leaf", Asset = AssetObject.Create<LogLeaf>() }, "", 0, 0);
      BotEdits.Connect(inner, "r", BotSlots.Children, "leaf", BotSlots.In);
      var outer = new BotDocument { Id = "outer", Kind = BotDocumentKind.BT };
      BotEdits.Add(outer, new SharedTreeNode { Id = "one", Document = "inner" }, "", 0, 0);
      BotEdits.Add(outer, new SharedTreeNode { Id = "two", Document = "inner" }, "", 0, 0);
      var state = new BotDebugState { IsAlive = true };
      state.Nodes.Add(new BotDebugNode { Id = "leaf/one", Status = BotDebugStatus.Failure });
      state.Nodes.Add(new BotDebugNode { Id = "leaf/two", Status = BotDebugStatus.Active });
      state.Blackboard.Add(("Key", "1"));

      var live = Live(state, outer, outer, inner);
      Assert.That((live.Of("one").Status, live.Of("two").Status), Is.EqualTo((BotDebugStatus.Failure, BotDebugStatus.Active)));
      live = Live(state, outer, inner);
      Assert.That(live.Of("leaf").Status, Is.EqualTo(BotDebugStatus.Active));
      Assert.That(live.ValueOf("Key"), Is.EqualTo("1"));
      live = Live(state, outer, new BotDocument { Id = "other", Kind = BotDocumentKind.BT });
      Assert.That(live.ValueOf("Key"), Is.Null, "the agent does not run this document");
    }
  }
}
