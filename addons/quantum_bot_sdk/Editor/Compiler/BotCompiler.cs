#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Buffers.Binary;
  using System.Collections.Generic;
  using System.IO;
  using System.Linq;
  using System.Security.Cryptography;
  using System.Text;

  /// <summary>
  /// Compiles a document into Quantum assets: the root (<see cref="HFSMRoot"/>, <see cref="BTRoot"/> or
  /// <see cref="UTRoot"/>), one asset per node, and the blackboard, its initializer and the default config when the
  /// document has such variables. The same document always gives the same assets with the same GUIDs. The
  /// order of the nodes in the document counts where nothing else decides, for example between transitions of the same
  /// priority. It only reads the document.
  /// </summary>
  public abstract class BotCompiler {
    readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<long, string> _guids = new();
    protected readonly string DocumentName;
    protected readonly BotCompilerResult Result = new();
    protected readonly BotScope Main;

    protected BotCompiler(BotDocument document, string name) {
      DocumentName = name;
      Main = new BotScope(document, "", Result);
    }

    /// <summary>Compiles <paramref name="document"/>.</summary>
    /// <param name="name">The name of the root asset. The other main assets start with it.</param>
    /// <param name="findDocument">Finds the document of a shared tree by its id, or returns null.</param>
    public static BotCompilerResult Compile(BotDocument document, string name, Func<string, BotDocument> findDocument = null) {
      BotCompiler compiler = document.Kind switch {
        BotDocumentKind.HFSM => new HfsmCompiler(document, name),
        BotDocumentKind.BT => new BtCompiler(document, name, findDocument ?? (_ => null)),
        BotDocumentKind.UT => new UtCompiler(document, name),
        _ => throw new ArgumentOutOfRangeException(nameof(document), document.Kind, "unknown document kind"),
      };
      compiler.CompileDocument();
      if (!compiler.Result.Success) {
        compiler.Result.Assets.Clear();
      }
      return compiler.Result;
    }

    protected abstract void CompileDocument();

    /// <summary>A GUID that depends on <paramref name="key"/> only.</summary>
    public static AssetGuid DeriveGuid(string key) {
      var hash = BinaryPrimitives.ReadInt64LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
      var value = hash & long.MaxValue & ~AssetGuid.ReservedBits;
      return new AssetGuid(value == 0 ? 1 : value);
    }

    /// <summary>A new main asset, added to the result.</summary>
    protected T CreateMain<T>(string name, long guid, string role) where T : AssetObject {
      var asset = AssetObject.Create<T>();
      Add(asset, name, guid != 0 ? new AssetGuid(guid) : DeriveGuid($"{Main.Document.Id}/{role}"), true, Main, null);
      return asset;
    }

    /// <summary>Gives the asset of <paramref name="node"/> its GUID and circuit id and adds it to the result.</summary>
    protected T AddNodeAsset<T>(BotScope scope, BotNode node, T asset, string prefix) where T : BotSDKAsset {
      asset.CircuitId = scope.CircuitId(node);
      // Only the document itself owns the node's own GUID: a shared tree is compiled once per use.
      var guid = scope == Main && node.Guid != 0 ? new AssetGuid(node.Guid) : DeriveGuid($"{Main.Document.Id}/{asset.CircuitId}");
      var name = prefix;
      foreach (var id in asset.CircuitId.Split('/')) {
        name += "_" + id[..Math.Min(8, id.Length)];
      }
      Add(asset, _names.Contains(name) ? $"{prefix}_{asset.CircuitId.Replace('/', '_')}" : name, guid, false, scope, node);
      return asset;
    }

    void Add(AssetObject asset, string name, AssetGuid guid, bool isMain, BotScope scope, BotNode node) {
      asset.Guid = guid;
      name = FileName(name);
      if (!_names.Add(name)) {
        scope.Error(node, $"there are two assets called {name}");
      }
      if (!_guids.TryAdd(guid.Value, name)) {
        scope.Error(node, $"{name} has the same GUID as {_guids[guid.Value]}");
      }
      Result.Assets.Add(new BotCompiledAsset(asset, name, isMain));
    }

    static string FileName(string name) {
      const string Forbidden = "/\\:*?\"<>|%@.";
      return string.Concat(name.Select(c => c < ' ' || Forbidden.Contains(c) ? '_' : c));
    }

    /// <summary>
    /// Creates the assets of the scope's AI functions, used or not, and then sets their fields: a function may take
    /// another one as input.
    /// </summary>
    protected void CreateFunctions(BotScope scope) {
      var functions = scope.Nodes.OfType<AssetNode>().Where(n => n.Asset is AIFunction).ToList();
      foreach (var node in functions) {
        scope.Functions.Add(node.Id, AddNodeAsset(scope, node, (AIFunction)BotObjects.Copy(node.Asset), node.Asset.GetType().Name));
      }
      foreach (var node in functions) {
        var function = scope.Functions[node.Id];
        scope.SetFields(node, function);
        if (function is ResponseCurve curve) {
          BotCurves.BakeIfNeeded(ref curve.Curve);
        }
      }
    }

    /// <summary>The assets of the actions chained to a slot of <paramref name="owner"/>, without the muted ones.</summary>
    protected AssetRef<AIAction>[] CreateActions(BotScope scope, BotNode owner, string slot) {
      var actions = new List<AssetRef<AIAction>>();
      foreach (var node in scope.Chain(owner, slot)) {
        if (!node.Muted && scope.TryGetAsset<AIAction>(node, out var source)) {
          var action = AddNodeAsset(scope, node, (AIAction)BotObjects.Copy(source), source.GetType().Name);
          scope.SetFields(node, action);
          action.Label = node.Name != source.GetType().Name ? node.Name : "";
          actions.Add(action);
        }
      }
      return actions.ToArray();
    }

    /// <summary>The blackboard and config of the variables of <paramref name="scopes"/>. The first of two equal names wins.</summary>
    protected void CreateVariables(IReadOnlyList<BotScope> scopes) {
      var document = Main.Document;
      var blackboard = Collect(scopes, BotVariableScope.Blackboard);
      if (blackboard.Count > 0) {
        var board = CreateMain<AIBlackboard>(DocumentName + "Blackboard", document.BlackboardGuid, "Blackboard");
        var initializer = CreateMain<AIBlackboardInitializer>(DocumentName + "BlackboardInitializer", document.BlackboardInitializerGuid, "BlackboardInitializer");
        board.InitializerRef = initializer;
        initializer.AIBlackboard = board;
        board.Entries = blackboard.Select(v => new AIBlackboardEntry {
          Key = new AIBlackboardValueKey { Key = v.Name },
          Type = BlackboardType(v),
        }).ToArray();
        initializer.InitialValues = blackboard.Where(v => v.HasDefault).Select(v => new AIBlackboardInitializer.AIBlackboardInitialValueEntry {
          Key = v.Name,
          Value = InitialValue(v),
        }).ToArray();
        Result.Blackboard = board;
        Result.BlackboardInitializer = initializer;
      }

      var values = Collect(scopes, BotVariableScope.Config);
      if (values.Count > 0) {
        var config = CreateMain<AIConfig>(DocumentName + "_DefaultConfig", document.ConfigGuid, "DefaultConfig");
        config.DefaultConfig = config;
        config.KeyValuePairs = values.OrderBy(v => v.Name, StringComparer.Ordinal).Select(v => new AIConfig.KeyValuePair {
          Key = v.Name,
          Type = v.Type,
          Value = v.HasDefault ? OnlyValue(v) : default,
        }).ToList();
        Result.Config = config;
      }
    }

    List<BotVariable> Collect(IReadOnlyList<BotScope> scopes, BotVariableScope kind) {
      var found = new Dictionary<string, BotVariable>();
      var result = new List<BotVariable>();
      // A shared tree used twice brings the same variables twice.
      foreach (var scope in scopes.DistinctBy(s => s.Document.Id)) {
        foreach (var variable in scope.Variables.Where(v => v.Scope == kind)) {
          if (variable.Name.Length == 0) {
            scope.Error(null, $"a {kind} variable has no name");
          } else if (!found.TryGetValue(variable.Name, out var first)) {
            if (variable.Type == AIConfig.EValueType.None || (kind == BotVariableScope.Blackboard && variable.Type == AIConfig.EValueType.String)) {
              scope.Error(null, $"the {kind} variable {variable.Name} cannot have the type {variable.Type}");
              continue;
            }
            found.Add(variable.Name, variable);
            result.Add(variable);
          } else if (first.Type != variable.Type) {
            scope.Error(null, $"the {kind} variable {variable.Name} has two types, {first.Type} and {variable.Type}");
          } else if (scope == scopes[0]) {
            scope.Error(null, $"there are two {kind} variables called {variable.Name}");
          } else {
            scope.Warning(null, $"the {kind} variable {variable.Name} is in several documents; the value of the first one is used");
          }
        }
      }
      return result;
    }

    static AIBlackboardValueType BlackboardType(BotVariable variable) => variable.Type switch {
      AIConfig.EValueType.Bool => AIBlackboardValueType.Boolean,
      AIConfig.EValueType.Byte => AIBlackboardValueType.Byte,
      AIConfig.EValueType.Int => AIBlackboardValueType.Integer,
      AIConfig.EValueType.FP => AIBlackboardValueType.FP,
      AIConfig.EValueType.FPVector2 => AIBlackboardValueType.Vector2,
      AIConfig.EValueType.FPVector3 => AIBlackboardValueType.Vector3,
      AIConfig.EValueType.EntityRef => AIBlackboardValueType.EntityRef,
      AIConfig.EValueType.AssetRef => AIBlackboardValueType.AssetRef,
      _ => throw new InvalidDataException($"{variable.Type} is not a blackboard type"),
    };

    static AIBlackboardInitializer.AIBlackboardInitialValue InitialValue(BotVariable variable) {
      var value = OnlyValue(variable);
      return new AIBlackboardInitializer.AIBlackboardInitialValue {
        AsBoolean = value.Boolean,
        AsByte = value.Byte,
        AsInteger = value.Integer,
        AsFP = value.FP,
        AsFPVector2 = value.FPVector2,
        AsFPVector3 = value.FPVector3,
        AsAssetRef = value.AssetRef,
      };
    }

    /// <summary>The variable's default with only the field of its type: the others may hold values of an earlier type.</summary>
    static AIConfig.Value OnlyValue(BotVariable variable) {
      var value = variable.Default;
      return variable.Type switch {
        AIConfig.EValueType.Int => new AIConfig.Value { Integer = value.Integer },
        AIConfig.EValueType.Bool => new AIConfig.Value { Boolean = value.Boolean },
        AIConfig.EValueType.Byte => new AIConfig.Value { Byte = value.Byte },
        AIConfig.EValueType.FP => new AIConfig.Value { FP = value.FP },
        AIConfig.EValueType.FPVector2 => new AIConfig.Value { FPVector2 = value.FPVector2 },
        AIConfig.EValueType.FPVector3 => new AIConfig.Value { FPVector3 = value.FPVector3 },
        AIConfig.EValueType.String => new AIConfig.Value { String = value.String },
        AIConfig.EValueType.AssetRef => new AIConfig.Value { AssetRef = value.AssetRef },
        _ => default,
      };
    }
  }
}
#endif
