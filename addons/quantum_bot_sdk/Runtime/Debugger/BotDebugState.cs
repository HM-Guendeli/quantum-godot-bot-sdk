#if DEBUG || TOOLS
namespace Quantum.BotSDK {
  using System.Collections.Generic;

  /// <summary>
  /// One AI agent of a running game: the game's number, the entity, the component that holds the agent, and which of the
  /// component's agents it is (<see cref="IBotSDKDebugInfoProvider"/> can give several).
  /// </summary>
  public readonly record struct BotAgentKey(int Game, EntityRef Entity, int Component, int Index);

  /// <summary>An agent in the debugger's list.</summary>
  /// <param name="Label">The label given to <see cref="BotSDKDebuggerSystem"/>, with slashes between the levels of the list; may be empty.</param>
  /// <param name="RootPath">Quantum's path of the compiled root asset: without res:// and extension.</param>
  public sealed record BotDebugAgent(BotAgentKey Key, string Label, string RootPath);

  public enum BotDebugStatus {
    None,
    /// <summary>The current state, a running tree node or a chosen consideration.</summary>
    Active,
    Success,
    Failure,
    /// <summary>A tree node that was left before it was done.</summary>
    Abort,
  }

  /// <summary>What a response curve got and gave.</summary>
  /// <param name="Input">The input as a part of the curve's length.</param>
  public readonly record struct BotDebugCurve(float Input, float Score);

  /// <summary>What the agent does at one node of its document. Numbers that do not apply are null.</summary>
  public sealed class BotDebugNode {
    /// <summary>The circuit id: the id of the node in its document, followed by the shared tree nodes it is in.</summary>
    public string Id = "";
    public BotDebugStatus Status;

    /// <summary>What a decorator's condition said last.</summary>
    public bool? Check;

    /// <summary>How much of a service's interval has passed, from 0 to 1.</summary>
    public float? Progress;
    public int? Rank;

    /// <summary>The rank comes from the momentum.</summary>
    public bool HasMomentum;
    public float? Score;

    /// <summary>The seconds until the consideration can be chosen again.</summary>
    public float? Cooldown;

    /// <summary>The response curves of a consideration, as far as they were looked at.</summary>
    public List<BotDebugCurve> Curves = new();
  }

  /// <summary>What one agent does in one verified frame.</summary>
  public sealed class BotDebugState {
    /// <summary>The number of last transitions of a state machine that are kept.</summary>
    public const int TransitionCount = 3;

    /// <summary>The entity still has the agent. If not, the rest is empty.</summary>
    public bool IsAlive;
    public string RootPath = "";

    /// <summary>The nodes with something to show.</summary>
    public List<BotDebugNode> Nodes = new();

    /// <summary>The ids of the last transitions of a state machine, the latest first.</summary>
    public List<string> Transitions = new();

    /// <summary>The entries of the agent's blackboard.</summary>
    public List<(string Name, string Value)> Blackboard = new();
  }
}
#endif
