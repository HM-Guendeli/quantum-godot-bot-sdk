namespace Quantum.Tests {
  using System;
  using System.Collections.Generic;
  using Photon.Deterministic;
  using Quantum.BotSDK;
  using Quantum.BotSDK.Editor;
  using Quantum.Testing;

  /// <summary>
  /// A frame with one entity that has the agents and the blackboard of the test, and the assets the test builds in code.
  /// Arrays are filled with empty ones, as Unity's serializer and the compiler do; the Bot SDK relies on it.
  /// </summary>
  public sealed unsafe class BotWorld : IDisposable {
    public const int Fps = 60;

    readonly List<AssetObject> _assets = new();
    FrameEmulator _emulator;
    long _guid = 5000;

    /// <summary>What the test's actions and leaves wrote, in order.</summary>
    public readonly List<string> Log = new();

    public EntityRef Bot { get; private set; }
    public Frame Frame => _emulator.Frame;
    public string LogText => string.Join(" ", Log);

    public T Add<T>(Action<T> init = null) where T : AssetObject {
      var asset = AssetObject.Create<T>(a => {
        a.Guid = new AssetGuid(++_guid);
        init?.Invoke(a);
      });
      foreach (var field in typeof(T).GetFields()) {
        if (field.FieldType.IsArray && !field.IsNotSerialized && field.GetValue(asset) == null) {
          field.SetValue(asset, Array.CreateInstance(field.FieldType.GetElementType(), 0));
        }
      }
      _assets.Add(asset);
      return asset;
    }

    /// <summary>Adds the assets of a compiled document.</summary>
    public void Add(BotCompilerResult result) => _assets.AddRange(result.Assets.ConvertAll(a => a.Asset));

    /// <summary>An action that writes <paramref name="text"/> to <see cref="Log"/>.</summary>
    public AssetRef<AIAction>[] Write(string text) => new AssetRef<AIAction>[] { Add<LogAction>(a => (a.World, a.Text) = (this, text)) };

    /// <summary>A leaf that logs its label and returns <paramref name="status"/>.</summary>
    public LogLeaf Leaf(int id, string label, BTStatus status) => Add<LogLeaf>(l => (l.Id, l.Label, l.World, l.Status) = (id, label, this, status));

    public static AssetRef<BTNode>[] Children(params BTNode[] nodes) => Array.ConvertAll(nodes, n => (AssetRef<BTNode>)n);

    public static BTDataIndex Data(int index) {
      var result = new BTDataIndex();
      result.SetIndexCompilerOnly(index);
      return result;
    }

    /// <summary>A blackboard with integer entries and their initial values.</summary>
    public AIBlackboard Blackboard(params (string Key, int Value)[] entries) {
      var board = Add<AIBlackboard>(b => b.Entries = Array.ConvertAll(entries, e => new AIBlackboardEntry { Type = AIBlackboardValueType.Integer, Key = new AIBlackboardValueKey { Key = e.Key } }));
      board.InitializerRef = Add<AIBlackboardInitializer>(i => {
        i.AIBlackboard = board;
        i.InitialValues = Array.ConvertAll(entries, e => new AIBlackboardInitializer.AIBlackboardInitialValueEntry { Key = e.Key, Value = { AsInteger = e.Value } });
      });
      return board;
    }

    /// <summary>Starts the frame with the bot; every step updates the agents it has.</summary>
    public void Start(AIBlackboard blackboard = null, HFSMRoot hfsm = null, BTRoot bt = null, UTRoot ut = null, bool history = false) {
      _emulator = new FrameEmulator(new FrameEmulator.Args {
        Systems = new SystemBase[] { new BotSDKSystem(), new BotSDKTimerSystem(), new AgentSystem() },
        SimulationConfig = FrameEmulator.CreateSimulationConfig(),
        RuntimeConfig = new RuntimeConfig(),
        SessionConfig = new DeterministicSessionConfig { PlayerCount = 1, UpdateFPS = Fps },
        Assets = _assets.ToArray(),
      });
      var f = Frame;
      Bot = f.Create();
      if (blackboard != null) {
        f.Add(Bot, new AIBlackboardComponent { Board = blackboard });
      }
      if (hfsm != null) {
        f.Add(Bot, new HFSMAgent { Data = new HFSMData { Root = hfsm, UsesStateHistory = history } });
      }
      if (bt != null) {
        f.Add(Bot, new BTAgent { Tree = bt });
      }
      if (ut != null) {
        var agent = new UTAgent();
        agent.UtilityReasoner.UTRoot = ut;
        f.Add(Bot, agent);
      }
    }

    public void Step(int ticks = 1) => _emulator.Step(ticks);

    public void Dispose() => _emulator?.Dispose();

    sealed class AgentSystem : SystemMainThread {
      public override void Update(Frame f) {
        foreach (var (entity, _) in f.GetComponentIterator<HFSMAgent>()) {
          HFSMManager.Update(f, f.DeltaTime, entity);
        }
        foreach (var (entity, _) in f.GetComponentIterator<BTAgent>()) {
          BTManager.Update(f, entity, f.Unsafe.TryGetPointer<AIBlackboardComponent>(entity, out var blackboard) ? blackboard : null);
        }
        foreach (var (entity, _) in f.GetComponentIterator<UTAgent>()) {
          UTManager.Update(f, entity);
        }
      }
    }
  }

  public sealed class LogAction : AIAction {
    [NonSerialized] public BotWorld World;
    [NonSerialized] public string Text;

    public override void Execute(Frame frame, EntityRef entity, ref AIContext aiContext) => World.Log.Add(Text);
  }

  public sealed class LogLeaf : BTLeaf {
    [NonSerialized] public BotWorld World;
    [NonSerialized] public BTStatus Status;

    protected override BTStatus OnUpdate(BTParams btParams, ref AIContext aiContext) {
      World.Log.Add(Label);
      return Status;
    }
  }

  public sealed class LogService : BTService {
    [NonSerialized] public BotWorld World;

    protected override void OnUpdate(BTParams btParams, ref AIContext aiContext) => World.Log.Add(Label);
  }

  /// <summary>Whether an integer of the blackboard is above zero.</summary>
  public sealed unsafe class BlackboardFlag : BTDecorator {
    public string Key;

    public override bool CheckConditions(BTParams btParams, ref AIContext aiContext) => btParams.Blackboard->GetInteger(btParams.Frame, Key) > 0;
  }

  public sealed unsafe class BlackboardRank : AIFunction<int> {
    public string Key;

    public override int Execute(Frame frame, EntityRef entity, ref AIContext aiContext) => aiContext.Blackboard->GetInteger(frame, Key);
  }
}
