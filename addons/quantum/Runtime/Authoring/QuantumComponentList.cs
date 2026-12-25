namespace Quantum {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using System.Reflection;
  using Godot;
  using Quantum.Prototypes;
  using GDictionary = Godot.Collections.Dictionary;

  /// <summary>
  /// The component prototypes of one entity in a scene (DEC-056): the resource a <see cref="QuantumEntityPrototype"/>
  /// node references, embedded in the scene or an external <c>.tres</c>, shared by several nodes or not, as the developer
  /// chooses. Its one codec root is a <c>ComponentPrototype[]</c> (<see cref="AssetPropertyCodec"/>; properties
  /// <c>Components/count</c>, <c>Components/&lt;i&gt;/__type</c>, <c>Components/&lt;i&gt;/...</c>), edited in Godot's
  /// inspector as an array with a type per element, picked by component name (<see cref="ComponentTypes"/>) and stored as
  /// the prototype's full name. The types offered are the concrete component prototypes of
  /// <see cref="AssetPropertyCodec.TypeTable"/> without <c>Transform2DPrototype</c>, <c>Transform3DPrototype</c> and
  /// <c>ViewPrototype</c>, which the baker adds implicitly, and without the physics collider, body and callbacks
  /// prototypes, which <see cref="QuantumEntityPrototype"/> edits on the node, as Unity's prototype editor leaves them out
  /// (<see cref="IsNodeComponent"/>; a file that names one keeps it, and the baker refuses it).
  /// <para>
  /// Entity references are stored in entity-reference mode (<see cref="EntityReferencePaths"/>): every <c>MapEntityId</c>
  /// is a <c>NodePath</c>, and every array, list or dictionary key or value array of them an <c>Array[NodePath]</c>, as
  /// authored, relative to the owning prototype node. They are not resolved here: <see cref="CreatePrototypes"/> gives
  /// the baker each path with the place it fills, once per owner, so one shared list resolves per owner.
  /// </para>
  /// <para>
  /// A value the codec does not accept (a component type that no longer compiles, a renamed field, a value out of range)
  /// is kept verbatim and written back on save. The values survive an editor assembly reload
  /// (<see cref="ISerializationListener"/>). Not an <see cref="AssetObject"/>: no GUID, not indexed. Like any Godot
  /// resource, one instance is used by one thread at a time.
  /// </para>
  /// </summary>
  [Tool, GlobalClass]
  public partial class QuantumComponentList : Resource, ISerializationListener {
    const string ComponentsPrefix = nameof(QuantumComponentListValues.Components) + "/";
    const string TypeSuffix = "/" + AssetPropertyCodec.TypeToken;

    /// <summary>
    /// The component prototypes an element does not offer: those the baker adds from the scene, and the physics ones
    /// <see cref="QuantumEntityPrototype"/> edits on the node, as Unity's prototype editor leaves them out of its list.
    /// </summary>
    static readonly Type[] NodeComponents = {
      typeof(Transform2DPrototype), typeof(Transform3DPrototype), typeof(ViewPrototype),
      typeof(PhysicsCollider2DPrototype), typeof(PhysicsBody2DPrototype), typeof(PhysicsCallbacks2DPrototype),
      typeof(PhysicsCollider3DPrototype), typeof(PhysicsBody3DPrototype), typeof(PhysicsCallbacks3DPrototype),
    };

    /// <summary>The component types an element offers, by component name: see <see cref="ComponentTypes"/>.</summary>
    static readonly Lazy<(string Name, string Prototype)[]> OfferedTypes = new Lazy<(string, string)[]>(() => AssetPropertyCodec.TypeTable
      .GetConcreteTypes(typeof(ComponentPrototype))
      .Where(t => !IsNodeComponent(t) && AssetCodecField.IsCreatableObject(t))
      .Select(t => (ComponentName(t), t.FullName))
      .OrderBy(c => c.Item1, StringComparer.OrdinalIgnoreCase)
      .ToArray());

    /// <summary>The component name of every concrete component prototype, by the prototype's full name.</summary>
    static readonly Lazy<Dictionary<string, string>> ComponentNames = new Lazy<Dictionary<string, string>>(() => AssetPropertyCodec.TypeTable
      .GetConcreteTypes(typeof(ComponentPrototype))
      .ToDictionary(t => t.FullName, ComponentName, StringComparer.Ordinal));

    /// <summary>
    /// The <c>__type</c> enum hint of an element: empty (no type yet) and the prototypes of <see cref="ComponentTypes"/>.
    /// Godot's dropdown where the editor's type picker is not there; the picker replaces it in the editor.
    /// </summary>
    static readonly Lazy<string> ComponentTypeNames = new Lazy<string>(() => "," + string.Join(",", OfferedTypes.Value.Select(c => c.Prototype)));

    QuantumComponentListValues _values = new QuantumComponentListValues();
    EntityReferencePaths _paths = new EntityReferencePaths();

    /// <summary>Properties kept verbatim, by name, in the order they were set. A Godot type, so it survives a reload.</summary>
    GDictionary _kept;

    /// <summary>The codec values across an editor assembly reload.</summary>
    GDictionary _reloadState;

    /// <summary>Errors and warnings reported while the resource has no path yet (<see cref="Report"/>).</summary>
    List<(bool Error, string Message)> _pendingReports;

    /// <summary>
    /// The component prototypes as edited; an element is null until its type is picked. Their <c>MapEntityId</c>s are
    /// handles of the list's paths, not map entities: the baker uses <see cref="CreatePrototypes"/>. Replaced by an editor
    /// assembly reload.
    /// </summary>
    public ComponentPrototype[] Components => _values.Components;

    /// <summary>
    /// The names of the properties kept verbatim because the codec did not accept them (an unknown type or field, a
    /// rejected value), in the order they were set; empty when there are none. They are not in
    /// <see cref="Components"/>, so the baker refuses a list that has any (a bake would lose them).
    /// </summary>
    internal string[] KeptProperties => _kept == null ? Array.Empty<string>() : _kept.Keys.Select(key => key.AsString()).ToArray();

    /// <summary>
    /// Copies of <see cref="Components"/> for one owning prototype node, index-aligned (null where an element has no
    /// type). Each entity reference with a path is replaced by <paramref name="resolve"/>(path, place): the path as
    /// authored (<c>NodePath</c> text, relative to the owning prototype node) and its property name in the list, such as
    /// <c>Components/2/Target</c> or <c>Components/2/Others/1</c> (<see cref="AssetPropertyCodec.Copy"/>). An empty path
    /// stays <see cref="MapEntityId.Invalid"/> without a call. Fields the codec does not store keep a new instance's values.
    /// </summary>
    /// <exception cref="ArgumentException">Two keys of a dictionary resolve to the same entity.</exception>
    public ComponentPrototype[] CreatePrototypes(Func<string, string, MapEntityId> resolve) {
      if (resolve == null) {
        throw new ArgumentNullException(nameof(resolve));
      }
      var copy = (QuantumComponentListValues)AssetPropertyCodec.Copy(_values, "", (id, place) => {
        var path = _paths.GetPath(id);
        return string.IsNullOrEmpty(path) ? MapEntityId.Invalid : resolve(path, place);
      });
      return copy.Components;
    }

    public override Godot.Collections.Array<GDictionary> _GetPropertyList() {
      var properties = new Godot.Collections.Array<GDictionary>();
      AssetPropertyCodec.AppendProperties(_values, "", properties, _paths);
      foreach (var property in properties) {
        if (IsElementType(property["name"].AsString())) {
          property["hint_string"] = ComponentTypeNames.Value;
        }
      }
      if (_kept != null && _kept.Count > 0) {
        // A kept value replaces the codec's property of the same name, so the file keeps what it had.
        for (var i = properties.Count - 1; i >= 0; --i) {
          if (_kept.ContainsKey(properties[i]["name"])) {
            properties.RemoveAt(i);
          }
        }
        foreach (var (name, value) in _kept) {
          properties.Add(new GDictionary {
            { "name", name },
            { "type", (int)value.VariantType },
            { "usage", (int)PropertyUsageFlags.Storage },
          });
        }
      }
      return properties;
    }

    public override Variant _Get(StringName property) {
      var name = property.ToString();
      if (!name.StartsWith(ComponentsPrefix, StringComparison.Ordinal)) {
        return default;
      }
      if (_kept != null && _kept.TryGetValue(name, out var kept)) {
        return kept;
      }
      return AssetPropertyCodec.TryGet(_values, name, _paths, out var value) ? value : default;
    }

    public override bool _Set(StringName property, Variant value) {
      var name = property.ToString();
      if (!name.StartsWith(ComponentsPrefix, StringComparison.Ordinal)) {
        return false;
      }
      SetProperty(name, value);
      return true;
    }

    void ISerializationListener.OnBeforeSerialize() {
      var state = new GDictionary();
      var properties = new Godot.Collections.Array<GDictionary>();
      AssetPropertyCodec.AppendProperties(_values, "", properties, _paths);
      foreach (var property in properties) {
        var name = property["name"].AsString();
        // A kept value survives in _kept and stays in place of the field's own value.
        if (_kept?.ContainsKey(name) != true && AssetPropertyCodec.TryGet(_values, name, _paths, out var value)) {
          state[name] = value;
        }
      }
      _reloadState = state;
    }

    void ISerializationListener.OnAfterDeserialize() {
      // Godot restored _kept; the values are rebuilt from the saved state with the reloaded types.
      var state = _reloadState;
      _reloadState = null;
      _values = new QuantumComponentListValues();
      _paths = new EntityReferencePaths();
      if (state != null) {
        foreach (var (name, value) in state) {
          SetProperty(name.AsString(), value);
        }
      }
      ApplyKept();
      NotifyPropertyListChanged();
    }

    /// <summary>Sets a codec property, or keeps the value verbatim when the codec does not accept it.</summary>
    void SetProperty(string name, Variant value) {
      switch (AssetPropertyCodec.TrySet(_values, name, value, _paths, out var error)) {
        case AssetPropertyResult.Set:
          _kept?.Remove(name);
          return;
        case AssetPropertyResult.ListChanged:
          _kept?.Remove(name);
          NotifyPropertyListChanged();
          return;
        case AssetPropertyResult.Rejected:
          Report(true, $"{name}: {error}; the value is kept as it is.");
          break;
        default:
          Report(false, $"{name}: not a stored value; the value is kept as it is.");
          break;
      }
      _kept ??= new GDictionary();
      _kept[name] = value;
    }

    /// <summary>Applies the kept values again after a reload; those the codec now accepts are no longer kept.</summary>
    void ApplyKept() {
      if (_kept == null || _kept.Count == 0) {
        return;
      }
      foreach (var (name, value) in _kept.ToArray()) {
        var result = AssetPropertyCodec.TrySet(_values, name.AsString(), value, _paths, out _);
        if (result is AssetPropertyResult.Set or AssetPropertyResult.ListChanged) {
          _kept.Remove(name);
        }
      }
    }

    /// <summary>
    /// The component types an element can take, as the editor's type picker offers them: the component's name as the DSL
    /// writes it (<c>PhysicsJoints3D</c>, <c>PlayerLink</c>; <see cref="ComponentName(Type)"/>) and the full name of its
    /// prototype, the value stored in <c>__type</c>; every concrete component prototype of
    /// <see cref="AssetPropertyCodec.TypeTable"/> except the implicit and node physics ones, ordered by name.
    /// </summary>
    internal static IReadOnlyList<(string Name, string Prototype)> ComponentTypes => OfferedTypes.Value;

    /// <summary>
    /// The component name of the prototype whose full name is <paramref name="prototype"/>, a stored <c>__type</c>: any
    /// concrete component prototype, implicit and node physics ones included; null for any other value.
    /// </summary>
    internal static string ComponentName(string prototype) {
      return prototype != null && ComponentNames.Value.TryGetValue(prototype, out var name) ? name : null;
    }

    /// <summary>
    /// The name of the component type of <paramref name="prototype"/>, the type of its <see cref="PrototypeAttribute"/> as
    /// <see cref="ComponentPrototype.PrototypeTypeToComponentType"/> reads it; the prototype's own name for one without
    /// the attribute (the code generator gives it to every prototype it writes).
    /// </summary>
    internal static string ComponentName(Type prototype) {
      return prototype.GetCustomAttribute<PrototypeAttribute>()?.Type.Name ?? prototype.Name;
    }

    /// <summary>
    /// Whether <paramref name="prototype"/> is a component prototype the list does not offer because the scene or the
    /// prototype node provides it: a transform, the view or a physics collider, body or callbacks.
    /// </summary>
    internal static bool IsNodeComponent(Type prototype) {
      return Array.IndexOf(NodeComponents, prototype) >= 0;
    }

    /// <summary>Whether <paramref name="name"/> is the <c>__type</c> of an element, <c>Components/&lt;i&gt;/__type</c>.</summary>
    internal static bool IsElementType(string name) {
      return name.StartsWith(ComponentsPrefix, StringComparison.Ordinal) && name.EndsWith(TypeSuffix, StringComparison.Ordinal)
        && name.IndexOf('/', ComponentsPrefix.Length) == name.Length - TypeSuffix.Length;
    }

    /// <summary>Reports what is still pending (<see cref="Report"/>) while the path is known: a bake disposes the lists it loads before the end of the frame.</summary>
    protected override void Dispose(bool disposing) {
      if (disposing) {
        FlushReports();
      }
      base.Dispose(disposing);
    }

    /// <summary>
    /// Reports an error or a warning prefixed with the resource. While Godot loads a file the resource has no path yet
    /// (it is set when the load returns), so the report waits for the end of the frame, when the path is known, or for
    /// <see cref="Dispose(bool)"/>, whichever comes first.
    /// </summary>
    void Report(bool error, string message) {
      if (!string.IsNullOrEmpty(ResourcePath)) {
        Push(error, $"{ResourcePath}: {message}");
        return;
      }
      if (_pendingReports == null) {
        _pendingReports = new List<(bool, string)>();
        Callable.From(FlushReports).CallDeferred();
      }
      _pendingReports.Add((error, message));
    }

    void FlushReports() {
      if (_pendingReports == null) {
        // Reported when the wrapper was disposed, before this deferred call.
        return;
      }
      var path = IsInstanceValid(this) ? ResourcePath : "";
      var file = string.IsNullOrEmpty(path) ? $"{nameof(QuantumComponentList)} (not saved)" : path;
      foreach (var (error, message) in _pendingReports) {
        Push(error, $"{file}: {message}");
      }
      _pendingReports = null;
    }

    static void Push(bool error, string message) {
      if (error) {
        GD.PushError(message);
      } else {
        GD.PushWarning(message);
      }
    }
  }
}
