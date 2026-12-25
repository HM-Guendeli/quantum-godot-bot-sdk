#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using System.Reflection;
  using Photon.Deterministic;

  /// <summary>
  /// One use of a document during a compilation: the compiled document itself, or a shared tree in the place of one
  /// <see cref="SharedTreeNode"/>. Holds the items in the order of the document and the lookups by link.
  /// </summary>
  public sealed class BotScope {
    readonly BotCompilerResult _result;
    readonly Dictionary<string, BotNode> _nodes = new();
    readonly Dictionary<string, BotVariable> _variables = new();
    readonly ILookup<(string, string), BotLink> _inputs;
    readonly ILookup<(string, string), BotLink> _outputs;

    /// <summary>What follows a node's id in the circuit ids of this use: empty, or a slash and the shared tree node.</summary>
    readonly string _suffix;

    internal readonly BotDocument Document;
    internal readonly IReadOnlyList<BotNode> Nodes;
    internal readonly IReadOnlyList<BotVariable> Variables;
    internal readonly Dictionary<string, AIFunction> Functions = new();

    /// <summary>Called for each <see cref="BTDataIndex"/> field, which counts them through the whole tree.</summary>
    internal Func<BTDataIndex> NextDataIndex;

    internal BotScope(BotDocument document, string suffix, BotCompilerResult result) {
      Document = document;
      _suffix = suffix;
      _result = result;
      Nodes = document.Nodes;
      Variables = document.Variables;
      foreach (var node in Nodes) {
        if (!_nodes.TryAdd(node.Id, node)) {
          Error(node, "two nodes have the same id");
        }
      }
      foreach (var variable in Variables) {
        if (!_variables.TryAdd(variable.Id, variable)) {
          Error(null, $"the variable {variable.Name} has the id of another one");
        }
      }
      _inputs = document.Links.ToLookup(l => (l.To, l.ToSlot));
      _outputs = document.Links.ToLookup(l => (l.From, l.FromSlot));
    }

    internal string CircuitId(BotNode node) => node.Id + _suffix;

    internal void Error(BotNode node, string text) => Add(true, node, text);

    internal void Warning(BotNode node, string text) => Add(false, node, text);

    void Add(bool isError, BotNode node, string text) {
      _result.Messages.Add(new BotCompilerMessage(isError, node == null ? text : $"{Describe(node)}: {text}", Document.Id, node?.Id ?? ""));
    }

    static string Describe(BotNode node) => node.Name.Length > 0 ? node.Name : node.GetType().Name;

    internal BotNode Find(string id) => _nodes.GetValueOrDefault(id ?? "");

    internal BotVariable FindVariable(string id) => _variables.GetValueOrDefault(id ?? "");

    /// <summary>The node linked to an input, or null.</summary>
    internal BotNode Source(BotNode node, string slot) {
      return _inputs[(node.Id, slot)].Select(l => Find(l.From)).FirstOrDefault(n => n != null);
    }

    /// <summary>The nodes an output leads to, without muted links, in the order of the links.</summary>
    internal IEnumerable<BotNode> Targets(BotNode node, string slot) {
      return _outputs[(node.Id, slot)].Where(l => !l.Muted).Select(l => Find(l.To)).Where(n => n != null);
    }

    /// <summary>The nodes chained to an output: its target, the target of that one's <see cref="BotSlots.Next"/>, and so on.</summary>
    internal List<BotNode> Chain(BotNode owner, string slot) {
      var chain = new List<BotNode>();
      for (var node = Targets(owner, slot).FirstOrDefault(); node != null; node = Targets(node, BotSlots.Next).FirstOrDefault()) {
        if (chain.Contains(node)) {
          Error(node, "it is linked back to itself");
          break;
        }
        chain.Add(node);
      }
      return chain;
    }

    /// <summary>The object of an asset node when it is a <typeparamref name="T"/>; otherwise reports an error.</summary>
    internal bool TryGetAsset<T>(BotNode node, out T asset) where T : AssetObject {
      asset = (node as AssetNode)?.Asset as T;
      if (asset != null) {
        return true;
      }
      if (node is AssetNode { Asset: null } missing) {
        Error(node, $"the game has no class {(string.IsNullOrEmpty(missing.MissingClass) ? "for it" : missing.MissingClass)}");
      } else {
        Error(node, $"it is linked where a {typeof(T).Name} is expected");
      }
      return false;
    }

    /// <summary>Sets the fields of <paramref name="asset"/>, a copy of the node's object, that links feed.</summary>
    internal void SetFields(AssetNode node, AssetObject asset) {
      foreach (var field in SerializedFields.Of(asset.GetType())) {
        if (field.FieldType == typeof(BTDataIndex) && NextDataIndex != null) {
          field.SetValue(asset, NextDataIndex());
        }
        if (!BotObjects.IsEditable(field)) {
          continue;
        }
        var source = Source(node, field.Name);
        if (source == null) {
          SetUnlinked(node, asset, field);
        } else {
          SetLinked(node, asset, field, source);
        }
      }
    }

    internal void SetFields(BotNode node, AssetObject asset) => SetFields((AssetNode)node, asset);

    void SetUnlinked(AssetNode node, AssetObject asset, FieldInfo field) {
      var value = field.GetValue(asset);
      var parameter = BotObjects.ParamValueType(field.FieldType);
      if (parameter != null) {
        // Only the value of an unlinked parameter counts: the rest may be left over from a former link.
        var unlinked = Activator.CreateInstance(field.FieldType);
        SetMember(unlinked, nameof(AIParamInt.Source), AIParamSource.Value);
        value = value == null ? null : field.FieldType.GetField(nameof(AIParamInt.DefaultValue)).GetValue(value);
        if (value != null) {
          SetMember(unlinked, nameof(AIParamInt.DefaultValue), value);
        }
        field.SetValue(asset, unlinked);
      }
      var required = field.GetCustomAttribute<BotSDKRequiredAttribute>();
      if (required == null) {
        return;
      }
      if (required.WarnUnlinkedOnly) {
        Error(node, $"{field.Name} must be linked");
      } else if (IsDefault(value)) {
        Error(node, $"{field.Name} must have a value or be linked");
      }
    }

    static bool IsDefault(object value) => value switch {
      null => true,
      string text => text.Length == 0,
      AIBlackboardValueKey key => string.IsNullOrEmpty(key.Key),
      Array array => array.Length == 0,
      _ => value.GetType().IsValueType && value.Equals(Activator.CreateInstance(value.GetType())),
    };

    void SetLinked(AssetNode node, AssetObject asset, FieldInfo field, BotNode source) {
      if (source is VariableNode reference) {
        var variable = FindVariable(reference.Variable);
        if (variable == null) {
          Error(source, "its variable no longer exists");
        } else {
          SetVariable(node, asset, field, variable);
        }
      } else if (source is AssetNode { Asset: AIFunction } && Functions.TryGetValue(source.Id, out var function)) {
        SetFunction(node, asset, field, function);
      } else {
        Error(node, $"{field.Name} is linked to {Describe(source)}, which gives no value");
      }
    }

    void SetVariable(AssetNode node, AssetObject asset, FieldInfo field, BotVariable variable) {
      if (field.FieldType == typeof(AIBlackboardValueKey)) {
        if (variable.Scope != BotVariableScope.Blackboard) {
          Error(node, $"{field.Name} needs a blackboard variable, and {variable.Name} is not one");
          return;
        }
        field.SetValue(asset, new AIBlackboardValueKey { Key = variable.Name });
        return;
      }

      object value = variable.Scope == BotVariableScope.Event ? variable.Name
        : BotObjects.ValueOf(variable.Type, variable.HasDefault ? variable.Default : default);
      var parameter = BotObjects.ParamValueType(field.FieldType);
      if (!BotObjects.TryConvert(value, parameter ?? field.FieldType, out var converted)) {
        Error(node, $"{field.Name} is a {(parameter ?? field.FieldType).Name}, and {variable.Name} is a {(variable.Scope == BotVariableScope.Event ? "event" : variable.Type)}");
        return;
      }
      if (parameter == null) {
        if (variable.Scope is BotVariableScope.Blackboard or BotVariableScope.Config) {
          Warning(node, $"{field.Name} is not an AIParam: it gets the default of {variable.Name}, not its value in the game");
        }
        field.SetValue(asset, converted);
        return;
      }
      var param = Activator.CreateInstance(field.FieldType);
      var (origin, key) = variable.Scope switch {
        BotVariableScope.Blackboard => (AIParamSource.Blackboard, variable.Name),
        BotVariableScope.Config => (AIParamSource.Config, variable.Name),
        _ => (AIParamSource.Value, null),
      };
      SetMember(param, nameof(AIParamInt.Source), origin);
      SetMember(param, nameof(AIParamInt.Key), key);
      SetMember(param, nameof(AIParamInt.DefaultValue), converted);
      field.SetValue(asset, param);
    }

    void SetFunction(AssetNode node, AssetObject asset, FieldInfo field, AIFunction function) {
      // A function that fills a list is referenced directly, any other through a parameter.
      if (BotObjects.IsAssetRef(field.FieldType)) {
        var target = field.FieldType.IsGenericType ? field.FieldType.GetGenericArguments()[0] : typeof(AssetObject);
        if (target.IsInstanceOfType(function)) {
          field.SetValue(asset, BotObjects.NewAssetRef(field.FieldType, function.Guid));
          return;
        }
      }
      var parameter = BotObjects.ParamValueType(field.FieldType);
      var reference = parameter == null ? null : field.FieldType.GetField(nameof(AIParamInt.FunctionRef));
      if (reference == null || parameter != BotObjects.FunctionResultType(function.GetType())) {
        Error(node, $"{field.Name} cannot take the result of a {function.GetType().Name}");
        return;
      }
      var param = Activator.CreateInstance(field.FieldType);
      SetMember(param, nameof(AIParamInt.Source), AIParamSource.Function);
      reference.SetValue(param, BotObjects.NewAssetRef(reference.FieldType, function.Guid));
      field.SetValue(asset, param);
    }

    static void SetMember(object target, string field, object value) => target.GetType().GetField(field).SetValue(target, value);
  }
}
#endif
