#if DEBUG || TOOLS
namespace Quantum.BotSDK {
  using System.Collections.Generic;
  using System.Linq;
  using Godot;
  using GArray = Godot.Collections.Array;

  /// <summary>
  /// The messages between the graph editor and a running game. The game says <see cref="Ready"/> once. The editor then asks
  /// a few times a second (<see cref="BotDebugRequest"/>) and gets one <see cref="BotDebugReply"/> each time. Neither side
  /// trusts the other: the messages of another version, or damaged ones, are not read.
  /// </summary>
  public static class BotDebugMessages {
    /// <summary>What Godot finds the receiver of a message by.</summary>
    public const string Capture = "bot_sdk";
    public const string Ready = Capture + ":ready";
    public const string Reply = Capture + ":reply";
    public const string Pull = Capture + ":pull";

    /// <summary><see cref="Pull"/> as the game gets it.</summary>
    public const string PullReceived = "pull";

    /// <summary>The most agents in a message. The filter finds the others.</summary>
    public const int MaxAgents = 500;

    /// <summary>The first value of each message. Change it with the content.</summary>
    public const int Version = 1;

    internal static bool TryGet<[MustBeVariant] T>(GArray data, int index, Variant.Type type, out T value) {
      if (index < data.Count && data[index].VariantType == type) {
        value = data[index].As<T>();
        return true;
      }
      value = default;
      return false;
    }

    internal static int[] Pack(BotAgentKey? agent) => agent is { } a ? new[] { a.Game, a.Entity.Index, a.Entity.Version, a.Component, a.Index } : System.Array.Empty<int>();

    internal static BotAgentKey? Unpack(int[] data, int at = 0) {
      return data.Length >= at + 5 ? new BotAgentKey(data[at], new EntityRef { Index = data[at + 1], Version = data[at + 2] }, data[at + 3], data[at + 4]) : null;
    }
  }

  /// <summary>What the editor wants to know.</summary>
  /// <param name="Agent">The agent to watch, or null.</param>
  /// <param name="WantsAgents">Whether to send the list of agents.</param>
  /// <param name="Filter">Only agents with this text in their label, root asset or entity are listed.</param>
  public sealed record BotDebugRequest(BotAgentKey? Agent, bool WantsAgents, string Filter) {
    public GArray Write() => new() { BotDebugMessages.Version, BotDebugMessages.Pack(Agent), WantsAgents, Filter };

    public static BotDebugRequest Read(GArray data) {
      return BotDebugMessages.TryGet(data, 0, Variant.Type.Int, out int version) && version == BotDebugMessages.Version
        && BotDebugMessages.TryGet(data, 1, Variant.Type.PackedInt32Array, out int[] agent)
        && BotDebugMessages.TryGet(data, 2, Variant.Type.Bool, out bool wantsAgents)
        && BotDebugMessages.TryGet(data, 3, Variant.Type.String, out string filter)
        ? new BotDebugRequest(BotDebugMessages.Unpack(agent), wantsAgents, filter) : null;
    }
  }

  /// <summary>What a game answers.</summary>
  public sealed class BotDebugReply {
    public int Frame;

    /// <summary>The agents, or null when they were not asked for.</summary>
    public List<BotDebugAgent> Agents;

    /// <summary>How many agents there are with those that did not fit.</summary>
    public int AgentCount;

    /// <summary>The names of the games in the process, by number.</summary>
    public Dictionary<int, string> Games = new();

    /// <summary>The agent that <see cref="State"/> is of.</summary>
    public BotAgentKey? Agent;
    public BotDebugState State;

    /// <summary>The instance id of the node that shows the agent's entity, or 0.</summary>
    public long View;

    public GArray Write() {
      var data = new GArray { BotDebugMessages.Version, Frame };
      if (Agents == null) {
        data.Add(default);
      } else {
        data.Add(new GArray {
          AgentCount, Agents.SelectMany(a => BotDebugMessages.Pack(a.Key)).ToArray(), Agents.Select(a => a.Label).ToArray(), Agents.Select(a => a.RootPath).ToArray(),
          Games.Keys.ToArray(), Games.Values.ToArray(),
        });
      }
      if (State == null) {
        data.Add(default);
        return data;
      }
      var nodes = State.Nodes;
      data.Add(new GArray {
        BotDebugMessages.Pack(Agent), View, State.IsAlive, State.RootPath, State.Transitions.ToArray(),
        State.Blackboard.Select(b => b.Name).ToArray(), State.Blackboard.Select(b => b.Value).ToArray(),
        nodes.Select(n => n.Id).ToArray(),
        nodes.SelectMany(n => new[] { (int)n.Status, n.Check is { } check ? check ? 1 : 0 : -1, n.Rank ?? int.MinValue, n.HasMomentum ? 1 : 0, n.Curves.Count }).ToArray(),
        nodes.SelectMany(n => new[] { n.Progress ?? float.NaN, n.Score ?? float.NaN, n.Cooldown ?? float.NaN }).ToArray(),
        nodes.SelectMany(n => n.Curves).SelectMany(c => new[] { c.Input, c.Score }).ToArray(),
      });
      return data;
    }

    /// <summary>Reads a message, or returns null when something in it is not as it should be.</summary>
    public static BotDebugReply Read(GArray data) {
      var reply = new BotDebugReply();
      if (!BotDebugMessages.TryGet(data, 0, Variant.Type.Int, out int version) || version != BotDebugMessages.Version || !BotDebugMessages.TryGet(data, 1, Variant.Type.Int, out reply.Frame)
        || data.Count != 4) {
        return null;
      }
      if (data[2].VariantType != Variant.Type.Nil && (data[2].VariantType != Variant.Type.Array || !reply.ReadAgents(data[2].AsGodotArray()))) {
        return null;
      }
      return data[3].VariantType == Variant.Type.Nil || (data[3].VariantType == Variant.Type.Array && reply.ReadState(data[3].AsGodotArray())) ? reply : null;
    }

    bool ReadAgents(GArray data) {
      if (!BotDebugMessages.TryGet(data, 0, Variant.Type.Int, out AgentCount) || !BotDebugMessages.TryGet(data, 1, Variant.Type.PackedInt32Array, out int[] keys)
        || !BotDebugMessages.TryGet(data, 2, Variant.Type.PackedStringArray, out string[] labels) || !BotDebugMessages.TryGet(data, 3, Variant.Type.PackedStringArray, out string[] roots)
        || !BotDebugMessages.TryGet(data, 4, Variant.Type.PackedInt32Array, out int[] games) || !BotDebugMessages.TryGet(data, 5, Variant.Type.PackedStringArray, out string[] names)
        || labels.Length > BotDebugMessages.MaxAgents || keys.Length != labels.Length * 5 || roots.Length != labels.Length || names.Length != games.Length) {
        return false;
      }
      Agents = labels.Select((label, i) => new BotDebugAgent(BotDebugMessages.Unpack(keys, i * 5).Value, label, roots[i])).ToList();
      for (var i = 0; i < games.Length; ++i) {
        Games[games[i]] = names[i];
      }
      return true;
    }

    bool ReadState(GArray data) {
      var state = new BotDebugState();
      if (!BotDebugMessages.TryGet(data, 0, Variant.Type.PackedInt32Array, out int[] agent) || !BotDebugMessages.TryGet(data, 1, Variant.Type.Int, out View)
        || !BotDebugMessages.TryGet(data, 2, Variant.Type.Bool, out state.IsAlive) || !BotDebugMessages.TryGet(data, 3, Variant.Type.String, out state.RootPath)
        || !BotDebugMessages.TryGet(data, 4, Variant.Type.PackedStringArray, out string[] transitions)
        || !BotDebugMessages.TryGet(data, 5, Variant.Type.PackedStringArray, out string[] names) || !BotDebugMessages.TryGet(data, 6, Variant.Type.PackedStringArray, out string[] values)
        || !BotDebugMessages.TryGet(data, 7, Variant.Type.PackedStringArray, out string[] ids) || !BotDebugMessages.TryGet(data, 8, Variant.Type.PackedInt32Array, out int[] whole)
        || !BotDebugMessages.TryGet(data, 9, Variant.Type.PackedFloat32Array, out float[] numbers) || !BotDebugMessages.TryGet(data, 10, Variant.Type.PackedFloat32Array, out float[] curves)
        || names.Length != values.Length || whole.Length != ids.Length * 5 || numbers.Length != ids.Length * 3) {
        return false;
      }
      state.Transitions.AddRange(transitions);
      state.Blackboard.AddRange(names.Zip(values));
      var next = 0;
      for (var i = 0; i < ids.Length; ++i) {
        var (status, check, rank, momentum, count) = (whole[i * 5], whole[i * 5 + 1], whole[i * 5 + 2], whole[i * 5 + 3], whole[i * 5 + 4]);
        if (status < 0 || status > (int)BotDebugStatus.Abort || count < 0 || count > (curves.Length - next) / 2) {
          return false;
        }
        var node = new BotDebugNode {
          Id = ids[i], Status = (BotDebugStatus)status, Check = check < 0 ? null : check == 1, Rank = rank == int.MinValue ? null : rank, HasMomentum = momentum == 1,
          Progress = Number(numbers[i * 3]), Score = Number(numbers[i * 3 + 1]), Cooldown = Number(numbers[i * 3 + 2]),
        };
        for (var c = 0; c < count; ++c, next += 2) {
          node.Curves.Add(new BotDebugCurve(curves[next], curves[next + 1]));
        }
        state.Nodes.Add(node);
      }
      (Agent, State) = (BotDebugMessages.Unpack(agent), state);
      return Agent != null;

      static float? Number(float value) => float.IsNaN(value) ? null : value;
    }
  }
}
#endif
