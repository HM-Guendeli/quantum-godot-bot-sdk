namespace Quantum {
  using System;
  using Godot;

  /// <summary>
  /// One pull of the state inspector (<see cref="QuantumStateProtocol.Pull"/>): which runner and frame, the component
  /// filters, the page, and what is unfolded (runner, globals, systems, entities). The editor fills one and sends <see cref="ToArray"/>; the game reads every
  /// pull into one reused instance (<see cref="Read"/>), which bounds every value, so a malformed message changes
  /// nothing but the reply. Main thread only.
  /// </summary>
  internal sealed class QuantumStateRequest {
    readonly EntityRef[] _unfolded = new EntityRef[QuantumStateProtocol.MaxUnfolded];

    /// <summary>The runner's index among the running runners; an index out of range picks none.</summary>
    public int Runner { get; set; }

    /// <summary>Whether the verified frame is shown; else the predicted one.</summary>
    public bool Verified { get; set; }

    /// <summary>The component ids every listed entity has.</summary>
    public ComponentSet With;

    /// <summary>The component ids no listed entity has.</summary>
    public ComponentSet Without;

    /// <summary>The first matching entity of the page, 0 or more.</summary>
    public int PageStart { get; set; }

    /// <summary>The rows of the page, 0 to <see cref="QuantumStateProtocol.MaxPageSize"/>; 0 while the entity list is folded.</summary>
    public int PageSize { get; set; } = QuantumStateProtocol.PageSize;

    /// <summary>The entities whose dump is asked for: the first <see cref="UnfoldedCount"/> of <see cref="Unfolded"/>.</summary>
    public ReadOnlySpan<EntityRef> Unfolded => _unfolded.AsSpan(0, UnfoldedCount);

    /// <summary>How many entities are unfolded, at most <see cref="QuantumStateProtocol.MaxUnfolded"/>.</summary>
    public int UnfoldedCount { get; private set; }

    /// <summary>Whether the runner's dump is asked for.</summary>
    public bool RunnerUnfolded { get; set; }

    /// <summary>Whether the globals' dump is asked for.</summary>
    public bool GlobalsUnfolded { get; set; }

    /// <summary>Whether the systems are asked for.</summary>
    public bool SystemsUnfolded { get; set; }

    /// <summary>Whether the component names are asked for (the editor has none yet).</summary>
    public bool ComponentNames { get; set; }

    /// <summary>Adds <paramref name="entity"/> to the unfolded entities; false when <see cref="QuantumStateProtocol.MaxUnfolded"/> are.</summary>
    public bool AddUnfolded(EntityRef entity) {
      if (UnfoldedCount == _unfolded.Length) {
        return false;
      }
      _unfolded[UnfoldedCount++] = entity;
      return true;
    }

    /// <summary>Forgets the unfolded entities.</summary>
    public void ClearUnfolded() {
      UnfoldedCount = 0;
    }

    /// <summary>The pull as the message's data, in <see cref="QuantumStateProtocol"/>'s slot order.</summary>
    public Godot.Collections.Array ToArray() {
      var unfolded = new int[UnfoldedCount * 2];
      for (var i = 0; i < UnfoldedCount; ++i) {
        unfolded[i * 2] = _unfolded[i].Index;
        unfolded[i * 2 + 1] = _unfolded[i].Version;
      }
      return new Godot.Collections.Array {
        Runner, Verified, Ids(With), Ids(Without), PageStart, PageSize, unfolded, RunnerUnfolded, GlobalsUnfolded, ComponentNames,
        SystemsUnfolded,
      };
    }

    /// <summary>
    /// Reads a pull's data into this instance. False, with this instance reset, when a slot is missing or of the wrong
    /// type. Out-of-range values are cut to their bounds; component ids outside <c>1..ComponentTypeId.Count-1</c> and
    /// entity references beyond <see cref="QuantumStateProtocol.MaxUnfolded"/> are left out.
    /// </summary>
    public bool Read(Godot.Collections.Array data) {
      Reset();
      if (data.Count != QuantumStateProtocol.PullSlots
          || !Is(data, QuantumStateProtocol.PullRunner, Variant.Type.Int)
          || !Is(data, QuantumStateProtocol.PullVerified, Variant.Type.Bool)
          || !Is(data, QuantumStateProtocol.PullWith, Variant.Type.PackedInt32Array)
          || !Is(data, QuantumStateProtocol.PullWithout, Variant.Type.PackedInt32Array)
          || !Is(data, QuantumStateProtocol.PullPageStart, Variant.Type.Int)
          || !Is(data, QuantumStateProtocol.PullPageSize, Variant.Type.Int)
          || !Is(data, QuantumStateProtocol.PullUnfolded, Variant.Type.PackedInt32Array)
          || !Is(data, QuantumStateProtocol.PullRunnerUnfolded, Variant.Type.Bool)
          || !Is(data, QuantumStateProtocol.PullGlobalsUnfolded, Variant.Type.Bool)
          || !Is(data, QuantumStateProtocol.PullComponentNames, Variant.Type.Bool)
          || !Is(data, QuantumStateProtocol.PullSystemsUnfolded, Variant.Type.Bool)) {
        return false;
      }
      Runner = Clamp(data[QuantumStateProtocol.PullRunner].AsInt64(), 0, int.MaxValue);
      Verified = data[QuantumStateProtocol.PullVerified].AsBool();
      With = ToSet(data[QuantumStateProtocol.PullWith].AsInt32Array());
      Without = ToSet(data[QuantumStateProtocol.PullWithout].AsInt32Array());
      PageStart = Clamp(data[QuantumStateProtocol.PullPageStart].AsInt64(), 0, int.MaxValue);
      PageSize = Clamp(data[QuantumStateProtocol.PullPageSize].AsInt64(), 0, QuantumStateProtocol.MaxPageSize);
      var unfolded = data[QuantumStateProtocol.PullUnfolded].AsInt32Array();
      for (var i = 0; i + 1 < unfolded.Length && AddUnfolded(new EntityRef { Index = unfolded[i], Version = unfolded[i + 1] }); i += 2) {
      }
      RunnerUnfolded = data[QuantumStateProtocol.PullRunnerUnfolded].AsBool();
      GlobalsUnfolded = data[QuantumStateProtocol.PullGlobalsUnfolded].AsBool();
      ComponentNames = data[QuantumStateProtocol.PullComponentNames].AsBool();
      SystemsUnfolded = data[QuantumStateProtocol.PullSystemsUnfolded].AsBool();
      return true;
    }

    void Reset() {
      Runner = 0;
      Verified = false;
      With = default;
      Without = default;
      PageStart = 0;
      PageSize = 0;
      UnfoldedCount = 0;
      RunnerUnfolded = false;
      GlobalsUnfolded = false;
      ComponentNames = false;
      SystemsUnfolded = false;
    }

    static bool Is(Godot.Collections.Array data, int slot, Variant.Type type) => data[slot].VariantType == type;

    static int Clamp(long value, int min, int max) => (int)Math.Clamp(value, min, max);

    /// <summary>The set of the registered component ids among <paramref name="ids"/>.</summary>
    static ComponentSet ToSet(int[] ids) {
      var set = default(ComponentSet);
      var count = ComponentTypeId.Type == null ? 0 : Math.Min(ComponentTypeId.Count, ComponentSet.MAX_COMPONENTS);
      foreach (var id in ids) {
        if (id > 0 && id < count) {
          set.Add(id);
        }
      }
      return set;
    }

    /// <summary>The component ids in <paramref name="set"/>, in ascending order.</summary>
    static int[] Ids(ComponentSet set) {
      var count = 0;
      for (var id = 1; id < ComponentSet.MAX_COMPONENTS; ++id) {
        if (set.IsSet(id)) {
          ++count;
        }
      }
      var ids = new int[count];
      count = 0;
      for (var id = 1; id < ComponentSet.MAX_COMPONENTS; ++id) {
        if (set.IsSet(id)) {
          ids[count++] = id;
        }
      }
      return ids;
    }
  }
}
