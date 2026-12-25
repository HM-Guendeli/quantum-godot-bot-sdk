namespace Quantum {
  using System;
  using System.Collections.Generic;
  using System.Text;
  using Godot;
  using Quantum.Core;

  /// <summary>
  /// Builds the answer to one state inspector pull (<see cref="QuantumStateProtocol.Frame"/>) from the runners under
  /// <see cref="QuantumRuntime"/>: their ids, the chosen frame's number, the live and the matching entity count, one page
  /// of matching entities (index, version, component ids) and the text dumps of what is unfolded, in Quantum's
  /// <see cref="FramePrinter"/> format (Unity's inspector dumps), with the instance id of each dumped entity's view node
  /// (<see cref="EntityViewManager.GetView"/>, 0 without one), whether <see cref="DebugCommand"/>s work, and, while unfolded,
  /// the systems with their enabled state. One pass over the entity pool, one bitset test per
  /// entity; the row buffer, the runner list and the printer are reused, so a pull without dumps allocates only the
  /// reply's few objects, whatever the entity count. The printer is created on the first dump. Main thread only, between
  /// two <c>Service()</c> calls.
  /// </summary>
  internal sealed unsafe class QuantumStateReplyBuilder {
    readonly List<QuantumRunner> _runners = new();
    readonly List<int> _dumpRefs = new();
    readonly List<string> _dumps = new();
    readonly List<long> _dumpViews = new();
    readonly List<EntityViewManager> _managers = new();
    readonly List<int> _systems = new();
    readonly List<string> _systemNames = new();
    readonly StringBuilder _text = new();
    int[] _rows = new int[256];
    string[] _componentNames;
    FramePrinter _printer;

    /// <summary>
    /// The reply to <paramref name="request"/> for the running runners among <paramref name="runtime"/>'s children, in
    /// <see cref="QuantumStateProtocol"/>'s slot order. The caller sends and disposes it.
    /// </summary>
    public Godot.Collections.Array Build(Node runtime, QuantumStateRequest request) {
      FindRunning(runtime, _runners);
      var runnerIds = new string[_runners.Count];
      for (var i = 0; i < runnerIds.Length; ++i) {
        runnerIds[i] = _runners[i].Id ?? "";
      }

      var runnerIndex = request.Runner < _runners.Count ? request.Runner : -1;
      var runner = runnerIndex < 0 ? null : _runners[runnerIndex];
      _runners.Clear();
      var frame = runner == null ? null : request.Verified ? runner.Game.Frames.Verified : runner.Game.Frames.Predicted;
      int entityCount = 0, matching = 0, rowLength = 0;
      _dumpRefs.Clear();
      _dumps.Clear();
      _dumpViews.Clear();
      _systems.Clear();
      _systemNames.Clear();
      string runnerDump = "", globalsDump = "";
      if (frame != null) {
        (entityCount, matching, rowLength) = FillRows(frame, request);
        if (request.UnfoldedCount > 0) {
          FindManagers(runtime, runner.Game);
        }
        foreach (var entity in request.Unfolded) {
          if (frame.Exists(entity)) {
            _dumpRefs.Add(entity.Index);
            _dumpRefs.Add(entity.Version);
            _dumps.Add(DumpEntity(frame, entity));
            _dumpViews.Add(ViewOf(entity));
          }
        }
        _managers.Clear();
        if (request.RunnerUnfolded) {
          runnerDump = DumpRunner(runner);
        }
        if (request.GlobalsUnfolded) {
          globalsDump = DumpGlobals(frame);
        }
        if (request.SystemsUnfolded) {
          foreach (var system in frame.SystemsRoot) {
            AddSystem(frame, system, 0);
          }
        }
      }

      var reply = new Godot.Collections.Array {
        runnerIds,
        runnerIndex,
        frame?.Number ?? -1,
        frame?.IsVerified ?? false,
        entityCount,
        matching,
        request.PageStart,
        Variant.CreateFrom(_rows.AsSpan(0, rowLength)),
        _dumpRefs.ToArray(),
        _dumps.ToArray(),
        _dumpViews.ToArray(),
        runnerDump,
        globalsDump,
        request.ComponentNames ? ComponentNames() : Array.Empty<string>(),
        QuantumStateResponder.CanSendCommands(runner?.Game),
        _systems.ToArray(),
        _systemNames.ToArray(),
      };
      _dumps.Clear();
      _systemNames.Clear();
      return reply;
    }

    /// <summary>
    /// Fills <paramref name="runners"/> with the running runners among <paramref name="runtime"/>'s children, in child
    /// order: the runner indices of pulls and commands.
    /// </summary>
    public static void FindRunning(Node runtime, List<QuantumRunner> runners) {
      runners.Clear();
      for (int i = 0, count = runtime.GetChildCount(); i < count; ++i) {
        if (runtime.GetChild(i) is QuantumRunnerNode { Runner: { IsRunning: true, Game.Frames.Verified: not null } running }) {
          runners.Add(running);
        }
      }
    }

    /// <summary>
    /// Adds <paramref name="system"/> and its children, depth first as Unity's inspector lists them: runtime index, depth
    /// and enabled flags to the systems, the type name to the names. The debug command system is left out.
    /// </summary>
    void AddSystem(Frame frame, SystemBase system, int depth) {
      if (QuantumStateCommand.IsCommandSystem(system)) {
        return;
      }
      _systems.Add(system.RuntimeIndex);
      _systems.Add(depth);
      _systems.Add((frame.SystemIsEnabledSelf(system) ? QuantumStateProtocol.SystemEnabledSelf : 0)
        | (frame.SystemIsEnabledInHierarchy(system) ? QuantumStateProtocol.SystemEnabledInHierarchy : 0));
      _systemNames.Add(system.GetType().Name);
      foreach (var child in system.ChildSystems) {
        AddSystem(frame, child, depth + 1);
      }
    }

    /// <summary>
    /// Counts the live and the matching entities of <paramref name="frame"/> and writes the matching ones on the
    /// requested page to the row buffer: index, version, component count, component ids. Returns the counts and the
    /// buffer's used length.
    /// </summary>
    (int EntityCount, int Matching, int RowLength) FillRows(Frame frame, QuantumStateRequest request) {
      var componentCount = Math.Min(ComponentTypeId.Count, ComponentSet.MAX_COMPONENTS);
      var pageEnd = (long)request.PageStart + request.PageSize;
      int entityCount = 0, matching = 0, length = 0;
      for (int index = 1, capacity = frame.EntityCapacity; index < capacity; ++index) {
        if (!frame.TryGetEntityByIndex(index, out var entity)) {
          continue;
        }
        ++entityCount;
        var set = frame.GetComponentSet(entity);
        if (!set.IsSupersetOf(request.With) || set.Overlaps(request.Without)) {
          continue;
        }
        if (matching >= request.PageStart && matching < pageEnd) {
          EnsureRowCapacity(length + 3 + componentCount);
          _rows[length++] = entity.Index;
          _rows[length++] = entity.Version;
          var countAt = length++;
          for (var id = 1; id < componentCount; ++id) {
            if (set.IsSet(id)) {
              _rows[length++] = id;
            }
          }
          _rows[countAt] = length - countAt - 1;
        }
        ++matching;
      }
      return (entityCount, matching, length);
    }

    /// <summary>The view managers in the tree that observe <paramref name="game"/>.</summary>
    void FindManagers(Node runtime, QuantumGame game) {
      var nodes = runtime.GetTree().GetNodesInGroup(EntityViewManager.Group);
      foreach (var node in nodes) {
        if (node is EntityViewManager manager && manager.Game == game) {
          _managers.Add(manager);
        }
      }
    }

    /// <summary>The instance id of <paramref name="entity"/>'s view node in one of the found managers, 0 without one.</summary>
    long ViewOf(EntityRef entity) {
      foreach (var manager in _managers) {
        if (manager.GetView(entity) is { } view) {
          return (long)view.GetInstanceId();
        }
      }
      return 0;
    }

    void EnsureRowCapacity(int length) {
      if (length > _rows.Length) {
        Array.Resize(ref _rows, Math.Max(length, _rows.Length * 2));
      }
    }

    /// <summary>Each component of <paramref name="entity"/> as a group named after its type, as Unity's inspector dumps it.</summary>
    string DumpEntity(Frame frame, EntityRef entity) {
      var printer = Printer;
      try {
        printer.Reset(frame);
        var set = frame.GetComponentSet(entity);
        for (int id = 1, count = Math.Min(ComponentTypeId.Count, ComponentSet.MAX_COMPONENTS); id < count; ++id) {
          if (set.IsSet(id)) {
            var type = ComponentTypeId.Type[id];
            printer.AddPointer(type.Name, frame.Unsafe.GetPointer(entity, id), type);
          }
        }
        return printer.ToString();
      } finally {
        printer.Reset(null);
      }
    }

    /// <summary>The frame's globals (<c>_globals_</c>), one group per field.</summary>
    string DumpGlobals(Frame frame) {
      var printer = Printer;
      try {
        printer.Reset(frame);
        printer.AddPointer("Globals", frame.Global, typeof(_globals_));
        return printer.ToString();
      } finally {
        printer.Reset(null);
      }
    }

    /// <summary>The runner and its session, in the dump format: Unity's runner fields without its config dumps.</summary>
    string DumpRunner(QuantumRunner runner) {
      var session = runner.Session;
      _text.Clear();
      Line(0, "Id", runner.Id);
      Line(0, "State", runner.State);
      Line(0, "DeltaTimeType", runner.DeltaTimeType);
      Line(0, "RecordingFlags", runner.RecordingFlags);
      if (runner.Communicator is { } communicator) {
        Line(0, "Communicator", "");
        Line(1, "IsConnected", communicator.IsConnected);
        Line(1, "ActorNumber", communicator.ActorNumber);
        Line(1, "RoundTripTime", communicator.RoundTripTime);
      }
      Line(0, "Session", "");
      Line(1, "GameMode", session.GameMode);
      Line(1, "PredictedFrame", session.FramePredicted?.Number);
      Line(1, "VerifiedFrame", session.FrameVerified?.Number);
      Line(1, "IsStalling", session.IsStalling);
      Line(1, "IsPaused", session.IsPaused);
      Line(1, "TimeScale", session.TimeScale);
      Line(1, "LocalInputOffset", session.LocalInputOffset);
      Line(1, "PredictedFrames", session.PredictedFrames);
      Line(1, "SimulationTimeElapsed", session.SimulationTimeElapsed);
      Line(1, "Stats", "");
      Line(2, "Ping", session.Stats.Ping);
      Line(2, "Offset", session.Stats.Offset);
      Line(2, "Predicted", session.Stats.Predicted);
      Line(2, "UpdateTime", session.Stats.UpdateTime);
      return _text.ToString();
    }

    void Line(int depth, string name, object value) {
      _text.Append(' ', depth * 2).Append(name).Append(':');
      var text = value?.ToString();
      if (!string.IsNullOrEmpty(text)) {
        _text.Append(' ').Append(text);
      }
      _text.Append('\n');
    }

    /// <summary>The component names by id (<c>""</c> for id 0), made once.</summary>
    string[] ComponentNames() {
      if (_componentNames == null && ComponentTypeId.Type is { Length: > 1 } types) {
        _componentNames = new string[types.Length];
        for (var i = 0; i < types.Length; ++i) {
          _componentNames[i] = types[i]?.Name ?? "";
        }
      }
      return _componentNames ?? Array.Empty<string>();
    }

    FramePrinter Printer => _printer ??= new FramePrinter();
  }
}
