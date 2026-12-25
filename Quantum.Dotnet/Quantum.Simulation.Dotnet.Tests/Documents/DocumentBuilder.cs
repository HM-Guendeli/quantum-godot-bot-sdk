namespace Quantum.Tests {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using Quantum.BotSDK.Editor;
  using Assert = NUnit.Framework.Assert;

  /// <summary>Writes documents in code. Ids are the names of the nodes.</summary>
  public sealed class DocumentBuilder {
    public readonly BotDocument Document;

    public DocumentBuilder(BotDocumentKind kind, string id = "doc") {
      Document = new BotDocument { Id = id, Kind = kind };
      if (kind == BotDocumentKind.BT) {
        Add(new RootNode(), "root");
      }
    }

    public T Add<T>(T node, string id, string graph = "") where T : BotNode {
      (node.Id, node.Name, node.Graph) = (id, id, graph);
      Document.Nodes.Add(node);
      return node;
    }

    public AssetNode Asset<T>(string id, Action<T> init = null, string graph = "") where T : AssetObject {
      var asset = AssetObject.Create<T>();
      init?.Invoke(asset);
      return Add(new AssetNode { Asset = asset }, id, graph);
    }

    public BotLink Link(string from, string fromSlot, string to, string toSlot = BotSlots.In) {
      var link = new BotLink { From = from, FromSlot = fromSlot, To = to, ToSlot = toSlot };
      Document.Links.Add(link);
      return link;
    }

    public BotVariable Variable(string name, BotVariableScope scope, AIConfig.EValueType type = AIConfig.EValueType.None, AIConfig.Value? value = null) {
      var variable = new BotVariable { Id = name, Name = name, Scope = scope, Type = type, HasDefault = value.HasValue, Default = value ?? default };
      Document.Variables.Add(variable);
      return variable;
    }

    /// <summary>Feeds a variable into a field.</summary>
    public void Feed(string variable, string node, string field) {
      Add(new VariableNode { Variable = variable }, $"{variable}>{node}.{field}", Document.FindNode(node).Graph);
      Link($"{variable}>{node}.{field}", BotSlots.Value, node, field);
    }

    // ---- HFSM ----

    /// <summary>A state that says <c>+name</c>, <c>name</c> and <c>-name</c>.</summary>
    public StateNode State(string id, bool isDefault = false, string graph = "") {
      foreach (var (slot, sign) in new[] { (BotSlots.OnEnter, "+"), (BotSlots.OnUpdate, ""), (BotSlots.OnExit, "-") }) {
        Asset<SayAction>($"{slot} {id}", a => a.Text = sign + id, id);
        Link(id, slot, $"{slot} {id}");
      }
      return Add(new StateNode { IsDefault = isDefault }, id, graph);
    }

    public TransitionNode Transition(string from, string to, int priority = 0, string trigger = "") {
      return Add(new TransitionNode { From = from, To = to, Priority = priority, Event = trigger }, $"{from}>{to}");
    }

    // ---- BT ----

    public AssetNode Child<T>(string parent, string id, int x = 0, Action<T> init = null) where T : BTNode {
      var node = Asset(id, init);
      node.X = x;
      Link(parent, BotSlots.Children, id);
      return node;
    }

    public AssetNode Leaf(string parent, string id, int x = 0, BTStatus status = BTStatus.Success) {
      return Child<SayLeaf>(parent, id, x, l => l.Status = status);
    }

    // ---- compiling ----

    public BotCompilerResult Compile(params BotDocument[] shared) => BotCompiler.Compile(Document, "Test", id => shared.FirstOrDefault(d => d.Id == id));

    public BotCompilerResult CompileWithoutErrors(params BotDocument[] shared) {
      var result = Compile(shared);
      Assert.That(result.Messages.Where(m => m.IsError), Is.Empty);
      return result;
    }

    /// <summary>Asserts that there is exactly one error, about the node <paramref name="node"/>.</summary>
    public void AssertError(string node, string text, params BotDocument[] shared) {
      var result = Compile(shared);
      Assert.That(result.Messages.Where(m => m.IsError).Select(m => m.NodeId), Is.EqualTo(new[] { node }), string.Join("\n", result.Messages));
      Assert.That(result.Messages.Single(m => m.IsError).Text, Does.Contain(text));
      Assert.That(result.Assets, Is.Empty);
    }
  }

  public static class CompilerResultExtensions {
    /// <summary>The asset of a node.</summary>
    public static T Get<T>(this BotCompilerResult result, string circuitId) where T : BotSDKAsset {
      return result.Assets.Select(a => a.Asset).OfType<T>().Single(a => a.CircuitId == circuitId);
    }

    /// <summary>The circuit ids of referenced assets.</summary>
    public static string[] Ids<T>(this BotCompilerResult result, IEnumerable<AssetRef<T>> references) where T : AssetObject {
      return references.Select(r => result.Assets.Select(a => a.Asset).OfType<BotSDKAsset>().Single(a => a.Guid == r.Id).CircuitId).ToArray();
    }
  }

  /// <summary>Writes a text to <see cref="Said"/>. Unlike the actions of <see cref="BotWorld"/> it survives the compiler's copy.</summary>
  public sealed class SayAction : AIAction {
    public static readonly List<string> Said = new();

    public string Text;

    public override void Execute(Frame frame, EntityRef entity, ref AIContext aiContext) => Said.Add(Text);
  }

  public sealed class SayLeaf : BTLeaf {
    public BTStatus Status;

    protected override BTStatus OnUpdate(BTParams btParams, ref AIContext aiContext) {
      SayAction.Said.Add(Label);
      return Status;
    }
  }

  public sealed class PassDecorator : BTDecorator {
    public BTDataIndex Index;

    public override bool CheckConditions(BTParams btParams, ref AIContext aiContext) => true;
  }

  /// <summary>Has a field of every sort the compiler can feed.</summary>
  public sealed class EveryFieldAction : AIAction {
    public AIParamInt IntParam;
    public AIParamFP FPParam;
    public AIParamString TextParam;
    public int Int;
    public BTStatus Enum;
    public string Text;
    public AIBlackboardValueKey Key;
    public AssetRef<EntityPrototype> Prototype;
    public int[] List;
  }

  public sealed class RequiredAction : AIAction {
    [BotSDKRequired] public AIParamInt Value;
    [BotSDKRequired(WarnUnlinkedOnly = true)] public AIParamInt Linked;
  }

  public sealed class Seven : AIFunction<int> {
    public override int Execute(Frame frame, EntityRef entity, ref AIContext aiContext) => 7;
  }

  public sealed class Yes : AIFunction<bool> {
    public override bool Execute(Frame frame, EntityRef entity, ref AIContext aiContext) => true;
  }
}
