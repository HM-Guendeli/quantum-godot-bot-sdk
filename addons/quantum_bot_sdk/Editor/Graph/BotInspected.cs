#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System.Collections.Generic;
  using System.Linq;
  using Godot;
  using Quantum.Editor;
  using GDictionary = Godot.Collections.Dictionary;

  /// <summary>
  /// A node, variable or comment of a document as an object with properties, for the inspector and for the value fields on the nodes.
  /// It finds its item by id, so it stays valid when an undo replaces the items.
  /// </summary>
  [Tool]
  public partial class BotInspected : RefCounted {
    const string DefaultPrefix = nameof(BotVariable.Default) + "/";
    const string ValueName = "Value";

    BotDocumentAsset _asset;
    string _id = "";

    /// <summary>Godot creates editor scripts through this constructor.</summary>
    public BotInspected() {
    }

    public BotInspected(BotDocumentAsset asset, string id) {
      _asset = asset;
      _id = id;
    }

    public string Id => _id;

    public BotDocumentAsset Asset => _asset;

    BotItem Item => _asset == null ? null : (BotItem)_asset.Document.FindNode(_id) ?? (BotItem)_asset.Document.FindVariable(_id) ?? BotNotes.Find(_asset.Document, _id);

    /// <summary>A property as Godot sees it, and where its value is.</summary>
    readonly record struct Entry(GDictionary Info, object Target, string Path);

    public override Godot.Collections.Array<GDictionary> _GetPropertyList() {
      var list = new Godot.Collections.Array<GDictionary>();
      foreach (var entry in Entries()) {
        list.Add(entry.Info);
      }
      return list;
    }

    /// <summary>The properties that show a field of a node's class. Empty when only a link can feed the field.</summary>
    public List<GDictionary> PropertiesOf(string field) {
      return Entries().Select(e => e.Info).Where(i => i["name"].AsString() is var name && (name == field || name.StartsWith(field + "/"))).ToList();
    }

    public override Variant _Get(StringName property) {
      var name = property.ToString();
      foreach (var entry in Entries()) {
        if (entry.Info["name"].AsString() == name) {
          return AssetPropertyCodec.TryGet(entry.Target, entry.Path, out var value) ? value : default;
        }
      }
      return default;
    }

    public override bool _Set(StringName property, Variant value) {
      if (!SetValue(property, value)) {
        return false;
      }
      _asset.EmitChanged();
      return true;
    }

    /// <summary>Sets a value without telling anyone.</summary>
    public bool SetValue(string name, Variant value) {
      foreach (var entry in Entries()) {
        if (entry.Info["name"].AsString() != name) {
          continue;
        }
        if (AssetPropertyCodec.TrySet(entry.Target, entry.Path, value, out var error) is not (AssetPropertyResult.Set or AssetPropertyResult.ListChanged)) {
          GD.PushError($"Bot SDK: {name}: {error}");
          return false;
        }
        if (Item is BotVariable && name is nameof(BotVariable.Type) or nameof(BotVariable.HasDefault) || name.EndsWith("/count")) {
          // Other properties are shown now.
          CallDeferred(GodotObject.MethodName.NotifyPropertyListChanged);
        }
        return true;
      }
      return false;
    }

    IEnumerable<Entry> Entries() {
      switch (Item) {
        case BotVariable variable:
          return VariableEntries(variable);
        case AssetNode { Asset: { } asset } node:
          return Codec(node, n => n is nameof(BotNode.Name) or nameof(AssetNode.Caption) ? n : null).Concat(FieldEntries(asset));
        case TransitionNode transition:
          return Codec(transition, n => n is nameof(BotNode.Name) or nameof(TransitionNode.Priority) ? n : null);
        case ConsiderationNode consideration:
          return Codec(consideration, n => n is nameof(BotNode.Name) or nameof(ConsiderationNode.BaseScore) or nameof(ConsiderationNode.Cooldown)
            or nameof(ConsiderationNode.CooldownCancelsMomentum) or nameof(ConsiderationNode.MomentumAmount) or nameof(ConsiderationNode.MomentumDecay)
            or nameof(ConsiderationNode.UseNestedMomentum) ? n : null);
        case BotNote note:
          return Codec(note, n => n == nameof(BotNote.Text) ? n : null).Select(e => {
            e.Info["hint"] = (int)PropertyHint.MultilineText;
            return e;
          });
        case { } item:
          return Codec(item, n => n == nameof(BotNode.Name) ? n : null);
        default:
          return Enumerable.Empty<Entry>();
      }
    }

    /// <summary>The fields of a node's class. An AIParam shows its value under its own name; its source is set by links.</summary>
    static IEnumerable<Entry> FieldEntries(AssetObject asset) {
      var fields = BotSlotRules.Fields(asset).ToDictionary(f => f.Name);
      return Codec(asset, path => {
        var root = path.Split('/')[0];
        if (!fields.TryGetValue(root, out var field) || BotSlotRules.IsKey(field) || field.FieldType == typeof(EntityRef)
          || field.DeclaringType == typeof(ResponseCurve) && root == nameof(ResponseCurve.Curve)) {
          return null;
        }
        if (BotObjects.ParamValueType(field.FieldType) is not { } type) {
          return path;
        }
        var value = $"{root}/{nameof(AIParamInt.DefaultValue)}";
        return type != typeof(EntityRef) && (path == value || path.StartsWith(value + "/")) ? root + path[value.Length..] : null;
      });
    }

    static IEnumerable<Entry> VariableEntries(BotVariable variable) {
      var value = DefaultPrefix + (variable.Type == AIConfig.EValueType.Int ? nameof(AIConfig.Value.Integer)
        : variable.Type == AIConfig.EValueType.Bool ? nameof(AIConfig.Value.Boolean) : variable.Type.ToString());
      return Codec(variable, path => {
        if (path == nameof(BotVariable.Name)) {
          return path;
        }
        if (variable.Scope == BotVariableScope.Event) {
          return null;
        }
        if (path == nameof(BotVariable.Type) || path == nameof(BotVariable.AssetClass) && variable.Type == AIConfig.EValueType.AssetRef) {
          return path;
        }
        if (variable.Type is AIConfig.EValueType.None or AIConfig.EValueType.EntityRef) {
          return null;
        }
        if (path == nameof(BotVariable.HasDefault)) {
          return variable.Scope == BotVariableScope.Blackboard ? path : null;
        }
        return variable.HasDefault && (path == value || path.StartsWith(value + "/")) ? ValueName + path[value.Length..] : null;
      });
    }

    /// <summary>The codec's properties of an object under the names <paramref name="rename"/> gives, without those it gives none.</summary>
    static IEnumerable<Entry> Codec(object target, System.Func<string, string> rename) {
      var properties = new Godot.Collections.Array<GDictionary>();
      AssetPropertyCodec.AppendProperties(target, "", properties);
      foreach (var info in properties) {
        var path = info["name"].AsString();
        if (rename(path) is { } name) {
          info["name"] = name;
          info["usage"] = (int)PropertyUsageFlags.Editor;
          yield return new Entry(info, target, path);
        }
      }
    }
  }
}
#endif
