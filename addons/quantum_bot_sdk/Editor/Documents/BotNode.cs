#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using Photon.Deterministic;

  /// <summary>A node of a document. The subclasses are the kinds of nodes.</summary>
  [Serializable]
  public abstract class BotNode : BotItem {
    public string Name = "";

    /// <summary>The graph the node is drawn in (<see cref="BotGraphs"/>).</summary>
    public string Graph = "";
    public int X;
    public int Y;

    /// <summary>The compiler leaves a muted state, transition, action, consideration or response curve out.</summary>
    public bool Muted;

    /// <summary>The GUID of the node's asset, or 0 to derive it from the ids of the document and the node.</summary>
    public long Guid;
  }

  /// <summary>An action, decision, AI function, or behaviour tree composite, leaf, decorator or service.</summary>
  [Serializable]
  public sealed class AssetNode : BotNode {
    /// <summary>An object of the node's class, with the values of the fields no link feeds. Null when the class is missing.</summary>
    [NonSerialized] public AssetObject Asset;

    /// <summary>The class the file names, when the game has no such class.</summary>
    [NonSerialized] public string MissingClass;

    /// <summary>A text shown on the node. It is not compiled.</summary>
    public string Caption = "";

    /// <summary>Composite and leaf: where the node with its decorators and services is in its own graph.</summary>
    public int EntryX;
    public int EntryY;
  }

  /// <summary>A state of an HFSM.</summary>
  [Serializable]
  public sealed class StateNode : BotNode {
    /// <summary>Whether its graph starts in it.</summary>
    public bool IsDefault;

    /// <summary>Draws all its transitions from one port.</summary>
    public bool Collapsed;

    /// <summary>Where the node with its action lists is in the state's own graph.</summary>
    public int EntryX;
    public int EntryY;
  }

  /// <summary>A transition of an HFSM. Its decision is in the graph with its id.</summary>
  [Serializable]
  public sealed class TransitionNode : BotNode {
    /// <summary>The state or transition set it leaves.</summary>
    public string From = "";

    /// <summary>The state, transition set or portal it enters.</summary>
    public string To = "";

    /// <summary>The event variable that triggers it, or empty.</summary>
    public string Event = "";
    public int Priority;

    /// <summary>Where the node with its event, decision and priority is in the transition's own graph.</summary>
    public int EntryX;
    public int EntryY;
  }

  /// <summary>Transitions shared by several states.</summary>
  [Serializable]
  public sealed class TransitionSetNode : BotNode {
    /// <summary>
    /// An ANY node: its transitions are added to the states of its graph. Otherwise the set is an asset, which
    /// transitions lead to.
    /// </summary>
    public bool IsAny;

    /// <summary>ANY node: the states it leaves out, or with <see cref="OnlyListed"/> the only ones it applies to.</summary>
    public string[] States = Array.Empty<string>();
    public bool OnlyListed;

    /// <summary>Draws all its transitions from one port.</summary>
    public bool Collapsed;
  }

  /// <summary>Stands for a state of another graph, as the target of transitions.</summary>
  [Serializable]
  public sealed class PortalNode : BotNode {
    public string Target = "";
  }

  /// <summary>The root of a behaviour tree.</summary>
  [Serializable]
  public sealed class RootNode : BotNode {
  }

  /// <summary>Runs the tree of another document in place of this node.</summary>
  [Serializable]
  public sealed class SharedTreeNode : BotNode {
    /// <summary>The <see cref="BotDocument.Id"/> of the other document.</summary>
    public string Document = "";
  }

  /// <summary>A consideration of a utility theory document.</summary>
  [Serializable]
  public sealed class ConsiderationNode : BotNode {
    public FP BaseScore;
    public FP Cooldown;
    public bool CooldownCancelsMomentum = true;
    public int MomentumAmount;
    public byte MomentumDecay;
    public bool UseNestedMomentum;

    /// <summary>Draws only the number of its response curves, not the curves.</summary>
    public bool Collapsed;

    /// <summary>Where the node that the links end or start at is in the graphs for actions, rank and commitment.</summary>
    public int ActionsX;
    public int ActionsY;
    public int RankX;
    public int RankY;
    public int CommitmentX;
    public int CommitmentY;
  }

  /// <summary>Feeds a variable into fields.</summary>
  [Serializable]
  public sealed class VariableNode : BotNode {
    public string Variable = "";
  }
}
#endif
