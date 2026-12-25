#if DEBUG || TOOLS
namespace Quantum.BotSDK {
  using System;
  using System.Collections.Generic;
  using System.Globalization;
  using System.Linq;
  using Photon.Deterministic;
  using Quantum.Core;

  /// <summary>
  /// The part of the debugger that runs in the game. It listens to the debug events of the simulation
  /// (<see cref="BotSDKEditorEvents"/>) for one selected agent, and reads the rest from the frame. What happened in a
  /// predicted frame is dropped: the same happens again, or not, in the verified one.
  /// Events may come from the simulation's worker threads; everything else is for the main thread, outside of the simulation.
  /// </summary>
  public sealed unsafe class BotDebugRecorder : IDisposable {
    static readonly int[] KnownComponents = {
      ComponentTypeId.GetComponentIndex(typeof(HFSMAgent)), ComponentTypeId.GetComponentIndex(typeof(BTAgent)), ComponentTypeId.GetComponentIndex(typeof(UTAgent)),
    };

    enum Kind {
      Transition,
      TreeStart,
      Abort,
      Inactive,
      Success,
      Failure,
      Check,
      CheckReset,
      Progress,
      ClearChosen,
      Chosen,
      Rank,
      Score,
      Curve,
    }

    readonly record struct Entry(Kind Kind, long Root, string Id, int Number = 0, bool Flag = false, FP Input = default, FP Score = default);

    readonly record struct Label(EntityRef Entity, int Component, string Text, Func<DelegateGetDebugInfo> Getter);

    readonly object _lock = new();

    /// <summary>What the frame that is being simulated has reported so far.</summary>
    readonly List<Entry> _entries = new();
    readonly List<Label> _newLabels = new();

    readonly Dictionary<(int Game, EntityRef Entity, int Component), Label> _labels = new();
    readonly Dictionary<string, BotDebugNode> _nodes = new();

    /// <summary>
    /// The results of the nodes since the tree started. A tree that is done is reset at once, so without them one that fails
    /// in each frame would show nothing.
    /// </summary>
    readonly Dictionary<string, BotDebugNode> _results = new();
    readonly List<string> _transitions = new();
    BotAgentKey? _selected;
    long _root;

    public BotDebugRecorder() {
      BotSDKDebuggerSystemCallbacks.SetEntityDebugLabel += OnLabel;
      BotSDKDebuggerSystemCallbacks.RemoveEntityFromDebugger += OnRemove;
      BotSDKEditorEvents.HFSM.HFSMStateChanged += OnStateChanged;
      BotSDKEditorEvents.BT.OnTreeStart += OnTreeStart;
      BotSDKEditorEvents.BT.OnDynamicFailure += OnAbort;
      BotSDKEditorEvents.BT.OnNodeInactive += OnInactive;
      BotSDKEditorEvents.BT.OnNodeSuccess += OnSuccess;
      BotSDKEditorEvents.BT.OnNodeFailure += OnFailure;
      BotSDKEditorEvents.BT.OnDecoratorChecked += OnChecked;
      BotSDKEditorEvents.BT.OnDecoratorReset += OnCheckReset;
      BotSDKEditorEvents.BT.OnServiceProgress += OnProgress;
      BotSDKEditorEvents.UT.ClearChosenConsiderations += OnClearChosen;
      BotSDKEditorEvents.UT.ConsiderationChosen += OnChosen;
      BotSDKEditorEvents.UT.ProcessedRank += OnRank;
      BotSDKEditorEvents.UT.ProcessedScore += OnScore;
      BotSDKEditorEvents.UT.ProcessedResponseCurve += OnCurve;
    }

    public void Dispose() {
      BotSDKDebuggerSystemCallbacks.SetEntityDebugLabel -= OnLabel;
      BotSDKDebuggerSystemCallbacks.RemoveEntityFromDebugger -= OnRemove;
      BotSDKEditorEvents.HFSM.HFSMStateChanged -= OnStateChanged;
      BotSDKEditorEvents.BT.OnTreeStart -= OnTreeStart;
      BotSDKEditorEvents.BT.OnDynamicFailure -= OnAbort;
      BotSDKEditorEvents.BT.OnNodeInactive -= OnInactive;
      BotSDKEditorEvents.BT.OnNodeSuccess -= OnSuccess;
      BotSDKEditorEvents.BT.OnNodeFailure -= OnFailure;
      BotSDKEditorEvents.BT.OnDecoratorChecked -= OnChecked;
      BotSDKEditorEvents.BT.OnDecoratorReset -= OnCheckReset;
      BotSDKEditorEvents.BT.OnServiceProgress -= OnProgress;
      BotSDKEditorEvents.UT.ClearChosenConsiderations -= OnClearChosen;
      BotSDKEditorEvents.UT.ConsiderationChosen -= OnChosen;
      BotSDKEditorEvents.UT.ProcessedRank -= OnRank;
      BotSDKEditorEvents.UT.ProcessedScore -= OnScore;
      BotSDKEditorEvents.UT.ProcessedResponseCurve -= OnCurve;
    }

    /// <summary>The agent whose events are kept.</summary>
    public BotAgentKey? Selected => _selected;

    public void Select(BotAgentKey? agent) {
      if (_selected == agent) {
        return;
      }
      lock (_lock) {
        _selected = agent;
        _entries.Clear();
      }
      Restart(0);
    }

    // ---- events ----

    void OnLabel(FrameBase frame, EntityRef entity, string text, int component, Func<DelegateGetDebugInfo> getter) {
      if (frame.IsVerified) {
        Add(new Label(entity, component, text ?? "", getter));
      }
    }

    void OnRemove(FrameBase frame, EntityRef entity, int component) {
      if (frame.IsVerified) {
        Add(new Label(entity, component, null, null));
      }
    }

    void Add(Label label) {
      lock (_lock) {
        _newLabels.Add(label);
      }
    }

    void OnStateChanged(EntityRef entity, string name, long root, long state, string transition, string id) => Add(entity, new Entry(Kind.Transition, root, transition));
    void OnTreeStart(EntityRef entity, long root) => Add(entity, new Entry(Kind.TreeStart, root, ""));
    void OnAbort(EntityRef entity, long root, long node, string id) => Add(entity, new Entry(Kind.Abort, root, id));
    void OnInactive(EntityRef entity, long root, long node, string id) => Add(entity, new Entry(Kind.Inactive, root, id));
    void OnSuccess(EntityRef entity, long root, long node, string id) => Add(entity, new Entry(Kind.Success, root, id));
    void OnFailure(EntityRef entity, long root, long node, string id) => Add(entity, new Entry(Kind.Failure, root, id));
    void OnChecked(EntityRef entity, long root, long node, string id, bool success) => Add(entity, new Entry(Kind.Check, root, id, Flag: success));
    void OnCheckReset(EntityRef entity, long root, long node, string id) => Add(entity, new Entry(Kind.CheckReset, root, id));
    void OnProgress(EntityRef entity, long root, string id, FP progress) => Add(entity, new Entry(Kind.Progress, root, id, Score: progress));
    void OnClearChosen(EntityRef entity, long root) => Add(entity, new Entry(Kind.ClearChosen, root, ""));
    void OnChosen(EntityRef entity, long root, string id) => Add(entity, new Entry(Kind.Chosen, root, id));
    void OnRank(EntityRef entity, long root, string id, int rank, bool isInMomentum) => Add(entity, new Entry(Kind.Rank, root, id, rank, isInMomentum));
    void OnScore(EntityRef entity, long root, string id, FP score) => Add(entity, new Entry(Kind.Score, root, id, Score: score));
    void OnCurve(EntityRef entity, long root, string id, int curve, FP input, FP score) => Add(entity, new Entry(Kind.Curve, root, id, curve, Input: input, Score: score));

    void Add(EntityRef entity, Entry entry) {
      // Most events are of other agents. The selection does not change while the simulation runs.
      if (_selected is not { } selected || selected.Entity != entity) {
        return;
      }
      lock (_lock) {
        _entries.Add(entry);
      }
    }

    // ---- frames ----

    /// <summary>Takes over what a frame reported when it is verified, and forgets it otherwise. Call it after each simulated frame.</summary>
    public void FrameSimulated(int game, Frame frame) {
      if (_newLabels.Count > 0) {
        foreach (var label in _newLabels) {
          if (label.Text == null) {
            _labels.Remove((game, label.Entity, label.Component));
          } else {
            _labels[(game, label.Entity, label.Component)] = label;
          }
        }
        _newLabels.Clear();
      }
      if (_entries.Count == 0) {
        return;
      }
      if (frame.IsVerified && _selected is { } selected && selected.Game == game && Find(frame, selected) is { } info) {
        Follow(info);
        foreach (var entry in _entries) {
          if (entry.Root == _root) {
            Apply(entry);
          }
        }
      }
      _entries.Clear();
    }

    /// <summary>Forgets a game that ended.</summary>
    public void Forget(int game) {
      foreach (var key in _labels.Keys.Where(k => k.Game == game).ToList()) {
        _labels.Remove(key);
      }
    }

    void Follow(IBotSDKDebugInfo info) {
      if (RootOf(info) is var root && root.Value != _root) {
        Restart(root.Value);
      }
    }

    void Restart(long root) {
      _root = root;
      _nodes.Clear();
      _results.Clear();
      _transitions.Clear();
    }

    BotDebugNode Node(string id) => Get(_nodes, id);

    static BotDebugNode Get(Dictionary<string, BotDebugNode> nodes, string id) {
      if (!nodes.TryGetValue(id ?? "", out var node)) {
        nodes.Add(id ?? "", node = new BotDebugNode { Id = id ?? "" });
      }
      return node;
    }

    void Apply(Entry entry) {
      switch (entry.Kind) {
        case Kind.Transition:
          // Entering the first state is not a transition.
          if (!string.IsNullOrEmpty(entry.Id)) {
            _transitions.Remove(entry.Id);
            _transitions.Insert(0, entry.Id);
            if (_transitions.Count > BotDebugState.TransitionCount) {
              _transitions.RemoveAt(BotDebugState.TransitionCount);
            }
          }
          break;
        case Kind.TreeStart:
          _nodes.Clear();
          _results.Clear();
          break;
        case Kind.Abort:
          Node(entry.Id).Status = BotDebugStatus.Abort;
          break;
        case Kind.Inactive:
          Node(entry.Id).Status = BotDebugStatus.None;
          break;
        case Kind.Success:
          Get(_results, entry.Id).Status = BotDebugStatus.Success;
          break;
        case Kind.Failure:
          Get(_results, entry.Id).Status = BotDebugStatus.Failure;
          break;
        case Kind.Check:
          Node(entry.Id).Check = Get(_results, entry.Id).Check = entry.Flag;
          break;
        case Kind.CheckReset:
          Node(entry.Id).Check = null;
          break;
        case Kind.Progress:
          Node(entry.Id).Progress = entry.Score.AsFloat;
          break;
        case Kind.ClearChosen:
          // A decision starts. Considerations that it does not look at have no rank or score.
          _nodes.Clear();
          break;
        case Kind.Chosen:
          Node(entry.Id).Status = BotDebugStatus.Active;
          break;
        case Kind.Rank:
          Node(entry.Id).Rank = entry.Number;
          Node(entry.Id).HasMomentum = entry.Flag;
          break;
        case Kind.Score:
          Node(entry.Id).Score = entry.Score.AsFloat;
          break;
        case Kind.Curve:
          var curves = Node(entry.Id).Curves;
          if (curves.Count == entry.Number) {
            curves.Add(new BotDebugCurve(entry.Input.AsFloat, entry.Score.AsFloat));
          }
          break;
      }
    }

    // ---- agents ----

    static AssetGuid RootOf(IBotSDKDebugInfo info) => info.Agent switch {
      HFSMAgent agent => agent.Data.Root.Id,
      BTAgent agent => agent.Tree.Id,
      UTAgent agent => agent.UtilityReasoner.UTRoot.Id,
      _ => default,
    };

    /// <summary>The agents of a component. Those without a root asset are left out, but counted.</summary>
    IEnumerable<(int Index, IBotSDKDebugInfo Info)> Agents(int game, Frame frame, EntityRef entity, int component) {
      if (!frame.Exists(entity) || !frame.Has(entity, component)) {
        yield break;
      }
      var getter = GetterOf(game, entity, component);
      if (getter == null) {
        yield break;
      }
      var agents = Enumerate(getter, frame, entity, component);
      for (var index = 0; agents.MoveNext(); ++index) {
        if (agents.Current is { } info && RootOf(info).IsValid) {
          yield return (index, info);
        }
      }
    }

    DelegateGetDebugInfo GetterOf(int game, EntityRef entity, int component) {
      return component == KnownComponents[0] ? HFSMAgent.GetDebugInfoList
        : component == KnownComponents[1] ? BTAgent.GetDebugInfoList
        : component == KnownComponents[2] ? UTAgent.GetDebugInfoList
        : _labels.GetValueOrDefault((game, entity, component)).Getter?.Invoke();
    }

    static IEnumerator<IBotSDKDebugInfo> Enumerate(DelegateGetDebugInfo getter, Frame frame, EntityRef entity, int component) {
      return getter(frame, entity, frame.Unsafe.TryGetPointer(entity, component, out void* pointer) ? pointer : null);
    }

    IBotSDKDebugInfo Find(Frame frame, BotAgentKey agent) {
      return Agents(agent.Game, frame, agent.Entity, agent.Component).Where(a => a.Index == agent.Index).Select(a => a.Info).FirstOrDefault();
    }

    /// <summary>
    /// The agents of a game: every HFSM, BT and UT agent, and those of other components that were given to
    /// <see cref="BotSDKDebuggerSystem"/>.
    /// </summary>
    public List<BotDebugAgent> ListAgents(int game, Frame frame) {
      var result = new List<BotDebugAgent>();
      var entities = new List<(EntityRef, int)>();
      foreach (var (entity, _) in frame.GetComponentIterator<HFSMAgent>()) {
        entities.Add((entity, KnownComponents[0]));
      }
      foreach (var (entity, _) in frame.GetComponentIterator<BTAgent>()) {
        entities.Add((entity, KnownComponents[1]));
      }
      foreach (var (entity, _) in frame.GetComponentIterator<UTAgent>()) {
        entities.Add((entity, KnownComponents[2]));
      }
      foreach (var key in _labels.Keys.Where(k => k.Game == game).ToList()) {
        if (!frame.Exists(key.Entity) || !frame.Has(key.Entity, key.Component)) {
          _labels.Remove(key);
        } else if (!KnownComponents.Contains(key.Component)) {
          entities.Add((key.Entity, key.Component));
        }
      }
      foreach (var (entity, component) in entities) {
        var label = _labels.TryGetValue((game, entity, component), out var found) ? found.Text : "";
        foreach (var (index, info) in Agents(game, frame, entity, component)) {
          result.Add(new BotDebugAgent(new BotAgentKey(game, entity, component, index), label, info.GetAssetPath(frame) ?? ""));
        }
      }
      return result;
    }

    // ---- state ----

    /// <summary>What the selected agent does in a verified frame, or null when none is selected.</summary>
    public BotDebugState Read(Frame frame) {
      if (_selected is not { } selected) {
        return null;
      }
      var state = new BotDebugState();
      if (Find(frame, selected) is not { } info) {
        return state;
      }
      Follow(info);
      state.IsAlive = true;
      state.RootPath = info.GetAssetPath(frame) ?? "";
      switch (info.Agent) {
        case HFSMAgent agent:
          if (agent.Data.CurrentState.Id.IsValid && frame.FindAsset<HFSMState>(agent.Data.CurrentState.Id) is { } current) {
            state.Nodes.Add(new BotDebugNode { Id = current.CircuitId, Status = BotDebugStatus.Active });
          }
          state.Transitions.AddRange(_transitions);
          break;
        case BTAgent agent:
          state.Nodes.AddRange((ReadTree(frame, agent) ? _nodes : _results).Values.Where(n => n.Status != BotDebugStatus.None || n.Check != null || n.Progress != null));
          break;
        case UTAgent agent:
          foreach (var node in _nodes.Values) {
            node.Cooldown = null;
          }
          if (frame.TryResolveDictionary(agent.UtilityReasoner.CooldownsDict, out var cooldowns)) {
            foreach (var pair in cooldowns) {
              Node(frame.FindAsset<Consideration>(new AssetGuid(pair.Key))?.CircuitId).Cooldown = pair.Value.AsFloat;
            }
          }
          state.Nodes.AddRange(_nodes.Values);
          break;
      }
      ReadBlackboard(frame, info.BlackboardComponent, state);
      return state;
    }

    /// <summary>
    /// Takes the states of the tree's nodes from the agent. A node that was aborted counts as inactive there, so only the
    /// event tells of it. False when the tree is done and starts anew in the next frame.
    /// </summary>
    bool ReadTree(Frame frame, BTAgent agent) {
      if (!frame.TryResolveList(agent.NodesStatus, out var statuses)) {
        return false;
      }
      var isRunning = false;
      var open = new Stack<AssetGuid>();
      open.Push(agent.Tree.Id);
      while (open.TryPop(out var guid)) {
        if (!guid.IsValid || frame.FindAsset<BTNode>(guid) is not { } node) {
          continue;
        }
        if (node is BTDecorator decorator) {
          open.Push(decorator.Child.Id);
        } else if (node is BTComposite composite) {
          foreach (var child in composite.Children) {
            open.Push(child.Id);
          }
        }
        if (node is BTRoot || node.Id < 0 || node.Id >= statuses.Count) {
          continue;
        }
        var status = (BTStatus)statuses[node.Id] switch {
          BTStatus.Running => BotDebugStatus.Active,
          BTStatus.Success => BotDebugStatus.Success,
          BTStatus.Failure => BotDebugStatus.Failure,
          BTStatus.Abort => BotDebugStatus.Abort,
          _ => BotDebugStatus.None,
        };
        isRunning |= status != BotDebugStatus.None;
        var recorded = Node(node.CircuitId);
        if (status != BotDebugStatus.None || recorded.Status != BotDebugStatus.Abort) {
          recorded.Status = status;
        }
      }
      return isRunning;
    }

    static void ReadBlackboard(Frame frame, AIBlackboardComponent blackboard, BotDebugState state) {
      if (!blackboard.Board.Id.IsValid || frame.FindAsset<AIBlackboard>(blackboard.Board.Id) is not { } asset || !frame.TryResolveDictionary(blackboard.Entries, out var entries)) {
        return;
      }
      foreach (var entry in asset.Entries) {
        if (entries.TryGetValue(entry.Key.Key.GetHashCodeDeterministic(), out var value)) {
          state.Blackboard.Add((entry.Key.Key, Text(frame, entry.Type, value.Value)));
        }
      }
    }

    static string Text(Frame frame, AIBlackboardValueType type, BlackboardValue value) {
      switch (type) {
        case AIBlackboardValueType.Boolean:
          return *value.BooleanValue ? "true" : "false";
        case AIBlackboardValueType.Byte:
          return value.ByteValue->ToString(CultureInfo.InvariantCulture);
        case AIBlackboardValueType.Integer:
          return value.IntegerValue->ToString(CultureInfo.InvariantCulture);
        case AIBlackboardValueType.FP:
          return Text(*value.FPValue);
        case AIBlackboardValueType.Vector2:
          return $"({Text(value.FPVector2Value->X)}, {Text(value.FPVector2Value->Y)})";
        case AIBlackboardValueType.Vector3:
          return $"({Text(value.FPVector3Value->X)}, {Text(value.FPVector3Value->Y)}, {Text(value.FPVector3Value->Z)})";
        case AIBlackboardValueType.EntityRef:
          var entity = *value.EntityRefValue;
          return entity == EntityRef.None ? "none" : frame.Exists(entity) ? entity.ToString() : $"{entity} (destroyed)";
        case AIBlackboardValueType.AssetRef:
          var guid = value.AssetRefValue->Id;
          return !guid.IsValid ? "none" : frame.FindAsset<AssetObject>(guid)?.Path is { Length: > 0 } path ? path[(path.LastIndexOf('/') + 1)..] : guid.ToString();
        default:
          return "?";
      }
    }

    static string Text(FP number) => number.AsFloat.ToString("0.###", CultureInfo.InvariantCulture);
  }
}
#endif
