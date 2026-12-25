#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;

  /// <summary>The AI model of a document.</summary>
  public enum BotDocumentKind {
    HFSM,
    BT,
    UT,
  }

  /// <summary>
  /// An AI document: what the visual editor edits and <see cref="BotCompiler"/> turns into Quantum assets. Plain C#
  /// without Godot types; <see cref="BotDocumentAsset"/> stores it. Everything is referenced by id, a GUID string.
  /// </summary>
  public sealed class BotDocument {
    /// <summary>The document's id. Shared trees refer to a document by it, and new asset GUIDs are derived from it.</summary>
    public string Id = NewId();
    public BotDocumentKind Kind;

    /// <summary>The GUIDs of the main assets, or 0 to derive them from <see cref="Id"/>.</summary>
    public long RootGuid;
    public long BlackboardGuid;
    public long BlackboardInitializerGuid;
    public long ConfigGuid;

    // The order counts: the compiler takes the items as they are here. New ones belong at the end.
    [NonSerialized] public List<BotVariable> Variables = new();
    [NonSerialized] public List<BotNode> Nodes = new();
    [NonSerialized] public List<BotLink> Links = new();
    [NonSerialized] public List<BotNote> Notes = new();

    public static string NewId() => Guid.NewGuid().ToString();

    public BotNode FindNode(string id) => Nodes.FirstOrDefault(n => n.Id == id);

    public BotVariable FindVariable(string id) => Variables.FirstOrDefault(v => v.Id == id);
  }

  /// <summary>Anything a document stores under an id.</summary>
  [Serializable]
  public abstract class BotItem {
    [NonSerialized] public string Id = BotDocument.NewId();
  }

  /// <summary>Where a variable lives.</summary>
  public enum BotVariableScope {
    /// <summary>A value compiled into the assets that use it.</summary>
    Constant,
    /// <summary>An entry of the agent's blackboard, changed at run time.</summary>
    Blackboard,
    /// <summary>A value of the agent's <see cref="AIConfig"/>.</summary>
    Config,
    /// <summary>An event name of an HFSM. It has no value.</summary>
    Event,
  }

  /// <summary>A constant, blackboard entry, config value or event of a document.</summary>
  [Serializable]
  public sealed class BotVariable : BotItem {
    public string Name = "";
    public BotVariableScope Scope;
    public AIConfig.EValueType Type;

    /// <summary>The full name of the asset class a variable of type <see cref="AIConfig.EValueType.AssetRef"/> refers to.</summary>
    public string AssetClass = "";

    /// <summary>Whether <see cref="Default"/> is used. A blackboard entry without a default is not initialized.</summary>
    public bool HasDefault;
    public AIConfig.Value Default;
  }

  /// <summary>A wire from an output of a node to an input of another. The slot names are in <see cref="BotSlots"/>.</summary>
  [Serializable]
  public sealed class BotLink : BotItem {
    public string From = "";
    public string FromSlot = "";
    public string To = "";

    /// <summary>One of <see cref="BotSlots"/>, or the name of the field of the target's asset that the wire feeds.</summary>
    public string ToSlot = "";

    /// <summary>The compiler ignores a muted link of a behaviour tree.</summary>
    public bool Muted;
  }

  /// <summary>A comment: a frame around <see cref="Nodes"/>, or a sticky note at a position when there are none.</summary>
  [Serializable]
  public sealed class BotNote : BotItem {
    public string Text = "";
    public string Graph = "";
    public int X;
    public int Y;
    public string[] Nodes = Array.Empty<string>();
  }

  /// <summary>The slots of a node that are not fields of its asset.</summary>
  public static class BotSlots {
    /// <summary>State and consideration: the first action of each list.</summary>
    public const string OnEnter = "OnEnter";
    public const string OnUpdate = "OnUpdate";
    public const string OnExit = "OnExit";

    /// <summary>Action, decorator and service: the next one of its chain. Consideration: its nested considerations.</summary>
    public const string Next = "Next";

    /// <summary>The input side of the links above and below.</summary>
    public const string In = "In";

    /// <summary>Root and composite: the child nodes.</summary>
    public const string Children = "Children";

    /// <summary>Composite and leaf: the first decorator and the first service.</summary>
    public const string Decorators = "Decorators";
    public const string Services = "Services";

    /// <summary>Transition: its decision.</summary>
    public const string Decision = "Decision";

    /// <summary>Logical decision: its operands, <c>Decisions/0</c>, <c>Decisions/1</c>, ...</summary>
    public const string DecisionsPrefix = "Decisions/";

    /// <summary>Consideration: the functions that give its rank and its commitment.</summary>
    public const string Rank = "Rank";
    public const string Commitment = "Commitment";

    /// <summary>The outputs of a variable node, and of a decision, function or event.</summary>
    public const string Key = "Key";
    public const string Value = "Value";
    public const string Result = "Result";
  }

  /// <summary>The names of the graphs inside a node. A state's or behaviour tree node's inner graph is its id alone.</summary>
  public static class BotGraphs {
    /// <summary>The graph of the document itself.</summary>
    public const string Root = "";

    /// <summary>The four graphs of a consideration: its id followed by one of these.</summary>
    public const string Actions = "/Actions";
    public const string Rank = "/Rank";
    public const string Commitment = "/Commitment";
    public const string Curves = "/Curves";
  }
}
#endif
