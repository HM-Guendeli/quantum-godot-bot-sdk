#if TOOLS
namespace Quantum.Editor {
  using System;
  using Godot;

  /// <summary>
  /// One answer of the game to a state inspector pull (<see cref="QuantumStateProtocol.Frame"/>), read from the message's
  /// data. <see cref="Read"/> checks every slot's type and gives null for a malformed message. Editor main thread.
  /// </summary>
  internal sealed class QuantumStateReply {
    /// <summary>The ids of the running runners, by index.</summary>
    public string[] Runners { get; private init; }

    /// <summary>The index of the runner shown, -1 when none.</summary>
    public int Runner { get; private init; }

    /// <summary>The shown frame's number, -1 when none.</summary>
    public int FrameNumber { get; private init; }

    /// <summary>Whether the shown frame is verified.</summary>
    public bool Verified { get; private init; }

    /// <summary>The frame's live entities.</summary>
    public int EntityCount { get; private init; }

    /// <summary>The entities that pass the filter.</summary>
    public int MatchingCount { get; private init; }

    /// <summary>The page's first matching entity.</summary>
    public int PageStart { get; private init; }

    /// <summary>The page's rows: index, version, component count, component ids, for each entity.</summary>
    public int[] Rows { get; private init; }

    /// <summary>The dumped entities: index and version pairs, in the order of <see cref="Dumps"/>.</summary>
    public int[] DumpRefs { get; private init; }

    /// <summary>The <see cref="FramePrinter"/> dump of each entity of <see cref="DumpRefs"/>.</summary>
    public string[] Dumps { get; private init; }

    /// <summary>The instance id of the view node of each entity of <see cref="DumpRefs"/>, 0 for one without a view.</summary>
    public long[] DumpViews { get; private init; }

    /// <summary>The runner's dump; empty when folded.</summary>
    public string RunnerDump { get; private init; }

    /// <summary>The globals' dump; empty when folded.</summary>
    public string GlobalsDump { get; private init; }

    /// <summary>The component names by id; empty unless asked for.</summary>
    public string[] ComponentNames { get; private init; }

    /// <summary>Whether the game runs Quantum's debug commands (built with <c>DEBUG</c> defined).</summary>
    public bool Commands { get; private init; }

    /// <summary>The systems, depth first: runtime index, depth and enabled flags for each; empty unless asked for.</summary>
    public int[] Systems { get; private init; }

    /// <summary>The type name of each system of <see cref="Systems"/>.</summary>
    public string[] SystemNames { get; private init; }

    /// <summary>The dump of <paramref name="entity"/>, or null when the reply has none.</summary>
    public string DumpOf(EntityRef entity) {
      for (var i = 0; i + 1 < DumpRefs.Length; i += 2) {
        if (DumpRefs[i] == entity.Index && DumpRefs[i + 1] == entity.Version && i / 2 < Dumps.Length) {
          return Dumps[i / 2];
        }
      }
      return null;
    }

    /// <summary>The instance id of <paramref name="entity"/>'s view node, 0 when it has none or the reply has no dump of it.</summary>
    public ulong ViewOf(EntityRef entity) {
      for (var i = 0; i + 1 < DumpRefs.Length; i += 2) {
        if (DumpRefs[i] == entity.Index && DumpRefs[i + 1] == entity.Version && i / 2 < DumpViews.Length) {
          return (ulong)DumpViews[i / 2];
        }
      }
      return 0;
    }

    /// <summary>The reply in <paramref name="data"/>, or null when a slot is missing or of the wrong type.</summary>
    public static QuantumStateReply Read(Godot.Collections.Array data) {
      if (data.Count != QuantumStateProtocol.FrameSlots
          || !Is(data, QuantumStateProtocol.FrameRunners, Variant.Type.PackedStringArray)
          || !Is(data, QuantumStateProtocol.FrameRunner, Variant.Type.Int)
          || !Is(data, QuantumStateProtocol.FrameNumber, Variant.Type.Int)
          || !Is(data, QuantumStateProtocol.FrameVerified, Variant.Type.Bool)
          || !Is(data, QuantumStateProtocol.FrameEntityCount, Variant.Type.Int)
          || !Is(data, QuantumStateProtocol.FrameMatchingCount, Variant.Type.Int)
          || !Is(data, QuantumStateProtocol.FramePageStart, Variant.Type.Int)
          || !Is(data, QuantumStateProtocol.FrameRows, Variant.Type.PackedInt32Array)
          || !Is(data, QuantumStateProtocol.FrameDumpRefs, Variant.Type.PackedInt32Array)
          || !Is(data, QuantumStateProtocol.FrameDumps, Variant.Type.PackedStringArray)
          || !Is(data, QuantumStateProtocol.FrameDumpViews, Variant.Type.PackedInt64Array)
          || !Is(data, QuantumStateProtocol.FrameRunnerDump, Variant.Type.String)
          || !Is(data, QuantumStateProtocol.FrameGlobalsDump, Variant.Type.String)
          || !Is(data, QuantumStateProtocol.FrameComponentNames, Variant.Type.PackedStringArray)
          || !Is(data, QuantumStateProtocol.FrameCommands, Variant.Type.Bool)
          || !Is(data, QuantumStateProtocol.FrameSystems, Variant.Type.PackedInt32Array)
          || !Is(data, QuantumStateProtocol.FrameSystemNames, Variant.Type.PackedStringArray)) {
        return null;
      }
      return new QuantumStateReply {
        Runners = data[QuantumStateProtocol.FrameRunners].AsStringArray(),
        Runner = data[QuantumStateProtocol.FrameRunner].AsInt32(),
        FrameNumber = data[QuantumStateProtocol.FrameNumber].AsInt32(),
        Verified = data[QuantumStateProtocol.FrameVerified].AsBool(),
        EntityCount = Math.Max(0, data[QuantumStateProtocol.FrameEntityCount].AsInt32()),
        MatchingCount = Math.Max(0, data[QuantumStateProtocol.FrameMatchingCount].AsInt32()),
        PageStart = Math.Max(0, data[QuantumStateProtocol.FramePageStart].AsInt32()),
        Rows = data[QuantumStateProtocol.FrameRows].AsInt32Array(),
        DumpRefs = data[QuantumStateProtocol.FrameDumpRefs].AsInt32Array(),
        Dumps = data[QuantumStateProtocol.FrameDumps].AsStringArray(),
        DumpViews = data[QuantumStateProtocol.FrameDumpViews].AsInt64Array(),
        RunnerDump = data[QuantumStateProtocol.FrameRunnerDump].AsString(),
        GlobalsDump = data[QuantumStateProtocol.FrameGlobalsDump].AsString(),
        ComponentNames = data[QuantumStateProtocol.FrameComponentNames].AsStringArray(),
        Commands = data[QuantumStateProtocol.FrameCommands].AsBool(),
        Systems = data[QuantumStateProtocol.FrameSystems].AsInt32Array(),
        SystemNames = data[QuantumStateProtocol.FrameSystemNames].AsStringArray(),
      };
    }

    static bool Is(Godot.Collections.Array data, int slot, Variant.Type type) => data[slot].VariantType == type;
  }
}
#endif
