#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using Godot;
  using GDictionary = Godot.Collections.Dictionary;

  /// <summary>
  /// The Godot resource that stores a <see cref="BotDocument"/>. Its <c>.tres</c> has one line per value, grouped by the id
  /// of the item: <c>Nodes/&lt;id&gt;/Name</c>, <c>Links/&lt;id&gt;/From</c>. The fields of a node's class are below
  /// <c>Fields</c>, stored by the addon's asset codec. Values equal to the default are left out, except those of node
  /// classes: a later change of a class must not change documents.
  /// <para>
  /// What a node's class does not have (the class or a field was renamed or removed) is kept and written back, so a broken
  /// build never empties a document.
  /// </para>
  /// </summary>
  [Tool, GlobalClass]
  public partial class BotDocumentAsset : Resource, ISerializationListener {
    const string Kind = "Kind";
    const string Class = "Class";
    const string Fields = "Fields/";

    static readonly Dictionary<string, Func<BotNode>> NodeKinds = new() {
      ["Asset"] = () => new AssetNode(),
      ["State"] = () => new StateNode(),
      ["Transition"] = () => new TransitionNode(),
      ["TransitionSet"] = () => new TransitionSetNode(),
      ["Portal"] = () => new PortalNode(),
      ["Root"] = () => new RootNode(),
      ["SharedTree"] = () => new SharedTreeNode(),
      ["Consideration"] = () => new ConsiderationNode(),
      ["Variable"] = () => new VariableNode(),
    };

    static readonly Dictionary<Type, string> KindNames = NodeKinds.ToDictionary(k => k.Value().GetType(), k => k.Key);

    /// <summary>The default values of the item types, as text.</summary>
    static readonly Dictionary<Type, Dictionary<string, string>> Defaults = new();

    BotDocument _document = new();

    /// <summary>Values the document has no place for, by property name. A Godot type, so it survives a reload.</summary>
    GDictionary _kept = new();

    /// <summary>All values across an editor assembly reload.</summary>
    GDictionary _reloadState;

    /// <summary>The stored document. After changing it, call <c>EmitChanged</c>.</summary>
    public BotDocument Document {
      get => _document;
      set => _document = value ?? new BotDocument();
    }

    public override Godot.Collections.Array<GDictionary> _GetPropertyList() {
      var names = new Godot.Collections.Array<GDictionary>();
      foreach (var (name, value) in Values()) {
        names.Add(new GDictionary {
          { "name", name },
          { "type", (int)value.VariantType },
          { "usage", (int)PropertyUsageFlags.Storage },
        });
      }
      return names;
    }

    public override Variant _Get(StringName property) {
      var name = property.ToString();
      if (_kept.TryGetValue(name, out var kept)) {
        return kept;
      }
      var parts = name.Split('/', 3);
      if (parts.Length < 3) {
        return parts.Length == 1 && AssetPropertyCodec.TryGet(_document, name, out var value) ? value : default;
      }
      return Find(parts[0], parts[1]) is { } item && TryGet(item, parts[2], out var result) ? result : default;
    }

    public override bool _Set(StringName property, Variant value) {
      var name = property.ToString();
      var parts = name.Split('/', 3);
      if (parts.Length == 1) {
        return AssetPropertyCodec.TrySet(_document, name, value, out _) is AssetPropertyResult.Set or AssetPropertyResult.ListChanged;
      }
      if (parts.Length != 3 || parts[0] is not ("Variables" or "Nodes" or "Links" or "Notes")) {
        return false;
      }
      if (!TrySetItem(parts[0], parts[1], parts[2], value)) {
        _kept[name] = value;
      }
      return true;
    }

    void ISerializationListener.OnBeforeSerialize() => _reloadState = SaveState();

    void ISerializationListener.OnAfterDeserialize() {
      SetState(_reloadState ?? new GDictionary());
      _reloadState = null;
    }

    /// <summary>Counts the calls of <see cref="RestoreState"/>, which replaces every item of the document.</summary>
    public int Restores { get; private set; }

    /// <summary>All values, by property name. Undo keeps these: Godot types survive an assembly reload.</summary>
    public GDictionary SaveState() {
      var state = new GDictionary();
      foreach (var (name, value) in Values()) {
        state[name] = value;
      }
      return state;
    }

    /// <summary>Goes back to what <see cref="SaveState"/> returned. The document is a new object afterwards.</summary>
    public void RestoreState(GDictionary state) {
      SetState(state);
      ++Restores;
      EmitChanged();
    }

    void SetState(GDictionary state) {
      _document = new BotDocument();
      _kept = new GDictionary();
      foreach (var (name, value) in state) {
        _Set(name.AsString(), value);
      }
    }

    /// <summary>Every stored value, in the order of the file.</summary>
    IEnumerable<(string Name, Variant Value)> Values() {
      yield return (nameof(BotDocument.Id), _document.Id);
      yield return (Kind, (int)_document.Kind);
      foreach (var (name, value) in Changed(_document)) {
        if (name is not (nameof(BotDocument.Id) or Kind)) {
          yield return (name, value);
        }
      }
      foreach (var (list, items) in Lists()) {
        foreach (var item in items) {
          var prefix = $"{list}/{item.Id}/";
          var written = new HashSet<string>();
          foreach (var (name, value) in ItemValues(item)) {
            written.Add(prefix + name);
            yield return (prefix + name, _kept.TryGetValue(prefix + name, out var kept) ? kept : value);
          }
          foreach (var (name, value) in _kept) {
            if (name.AsString() is var text && text.StartsWith(prefix, StringComparison.Ordinal) && !written.Contains(text)) {
              yield return (text, value);
            }
          }
        }
      }
      // Nodes of a kind that this version does not know.
      foreach (var (name, value) in _kept) {
        var parts = name.AsString().Split('/', 3);
        if (parts[0] == "Nodes" && _document.FindNode(parts[1]) == null && _kept.ContainsKey($"Nodes/{parts[1]}/{Kind}")) {
          yield return (name.AsString(), value);
        }
      }
    }

    IEnumerable<(string, IEnumerable<BotItem>)> Lists() {
      yield return ("Variables", _document.Variables);
      yield return ("Nodes", _document.Nodes);
      yield return ("Links", _document.Links);
      yield return ("Notes", _document.Notes);
    }

    BotItem Find(string list, string id) => list switch {
      "Variables" => _document.FindVariable(id),
      "Nodes" => _document.FindNode(id),
      "Links" => _document.Links.FirstOrDefault(l => l.Id == id),
      "Notes" => _document.Notes.FirstOrDefault(n => n.Id == id),
      _ => null,
    };

    static IEnumerable<(string, Variant)> ItemValues(BotItem item) {
      if (item is BotNode) {
        yield return (Kind, KindNames[item.GetType()]);
      }
      foreach (var value in Changed(item)) {
        yield return value;
      }
      if (item is not AssetNode node) {
        yield break;
      }
      yield return (Class, node.Asset?.GetType().FullName ?? node.MissingClass ?? "");
      if (node.Asset != null) {
        var properties = new Godot.Collections.Array<GDictionary>();
        AssetPropertyCodec.AppendProperties(node.Asset, "", properties);
        foreach (var name in properties.Select(p => p["name"].AsString())) {
          if (IsEditable(node.Asset, name) && AssetPropertyCodec.TryGet(node.Asset, name, out var value)) {
            yield return (Fields + name, value);
          }
        }
      }
    }

    static bool IsEditable(AssetObject asset, string property) {
      var field = SerializedFields.Of(asset.GetType()).FirstOrDefault(f => f.Name == property.Split('/')[0]);
      return field != null && BotObjects.IsEditable(field);
    }

    /// <summary>
    /// The values of an object that differ from a new one. The first one is always there: without any value the item
    /// would be gone.
    /// </summary>
    static IEnumerable<(string, Variant)> Changed(object item) {
      if (!Defaults.TryGetValue(item.GetType(), out var defaults)) {
        var fresh = Activator.CreateInstance(item.GetType());
        Defaults.Add(item.GetType(), defaults = Properties(fresh).ToDictionary(p => p.Item1, p => GD.VarToStr(p.Item2)));
      }
      var first = true;
      foreach (var (name, value) in Properties(item)) {
        if (first || defaults.GetValueOrDefault(name) != GD.VarToStr(value)) {
          yield return (name, value);
        }
        first = false;
      }
    }

    static List<(string, Variant)> Properties(object item) {
      var properties = new Godot.Collections.Array<GDictionary>();
      AssetPropertyCodec.AppendProperties(item, "", properties);
      var result = new List<(string, Variant)>();
      foreach (var property in properties) {
        var name = property["name"].AsString();
        if (AssetPropertyCodec.TryGet(item, name, out var value)) {
          result.Add((name, value));
        }
      }
      return result;
    }

    static bool TryGet(BotItem item, string name, out Variant value) {
      if (item is BotNode && name == Kind) {
        value = KindNames[item.GetType()];
        return true;
      }
      if (item is AssetNode node) {
        if (name == Class) {
          value = node.Asset?.GetType().FullName ?? node.MissingClass ?? "";
          return true;
        }
        if (name.StartsWith(Fields, StringComparison.Ordinal)) {
          value = default;
          return node.Asset != null && AssetPropertyCodec.TryGet(node.Asset, name[Fields.Length..], out value);
        }
      }
      return AssetPropertyCodec.TryGet(item, name, out value);
    }

    /// <summary>Sets a value of an item, which is created by its first value. False when there is no place for the value.</summary>
    bool TrySetItem(string list, string id, string name, Variant value) {
      var item = Find(list, id);
      if (item == null) {
        switch (list) {
          case "Variables":
            _document.Variables.Add((BotVariable)(item = new BotVariable()));
            break;
          case "Links":
            _document.Links.Add((BotLink)(item = new BotLink()));
            break;
          case "Notes":
            _document.Notes.Add((BotNote)(item = new BotNote()));
            break;
          default:
            if (name != Kind || !NodeKinds.TryGetValue(value.AsString(), out var create)) {
              if (name == Kind) {
                GD.PushError($"{ResourcePath}: node {id} has the unknown kind '{value}'; it is kept as it is.");
              }
              return false;
            }
            _document.Nodes.Add((BotNode)(item = create()));
            break;
        }
        item.Id = id;
      }
      if (item is BotNode && name == Kind) {
        return true;
      }
      object target = item;
      if (item is AssetNode node) {
        if (name == Class) {
          SetClass(node, value.AsString());
          return true;
        }
        if (name.StartsWith(Fields, StringComparison.Ordinal)) {
          if (node.Asset == null) {
            return false;
          }
          (target, name) = (node.Asset, name[Fields.Length..]);
        }
      }
      if (AssetPropertyCodec.TrySet(target, name, value, out var error) is AssetPropertyResult.Set or AssetPropertyResult.ListChanged) {
        return true;
      }
      GD.PushWarning($"{ResourcePath}: {name} of node {(item as BotNode)?.Name} ({id}): {error ?? "there is no such field"}; the value is kept as it is.");
      return false;
    }

    static void SetClass(AssetNode node, string name) {
      node.Asset = null;
      node.MissingClass = null;
      if (AssetPropertyCodec.TypeTable.TryResolve(typeof(BotSDKAsset), name, out var type)) {
        node.Asset = AssetObject.Create(type);
        AssetPropertyCodec.CreateMissingObjects(node.Asset);
      } else {
        node.MissingClass = name;
        GD.PushError($"Bot SDK: the game has no class {name}, which the node {node.Name} ({node.Id}) uses; its values are kept.");
      }
    }
  }
}
#endif
