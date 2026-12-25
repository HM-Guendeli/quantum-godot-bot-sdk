namespace Quantum {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using Godot;
  using GDictionary = Godot.Collections.Dictionary;

  /// <summary>
  /// The one Godot resource for every Quantum asset (DEC-048): it embeds an unchanged <see cref="AssetObject"/> and stores
  /// its type name, its GUID and one property per serialized field (<see cref="AssetPropertyCodec"/>), so a <c>.tres</c>
  /// has one line per field and Godot's inspector edits them. <c>AssetObject.Identifier</c> is not a property: the GUID
  /// is <see cref="Guid"/>, the path is set by the loader (DEC-050).
  /// <para>
  /// A property the codec does not accept (the asset type no longer exists, a field was renamed, a value is out of range)
  /// is kept verbatim and written back on save, so a broken build never empties an asset; it is applied again when the
  /// type changes. Before an editor assembly reload the values are saved in a Godot dictionary and applied again after it
  /// (<see cref="ISerializationListener"/>). Errors name the file and the property. Like any Godot resource, one instance
  /// is used by one thread at a time.
  /// </para>
  /// </summary>
  [Tool, GlobalClass]
  public partial class QuantumAsset : Resource, ISerializationListener {
    static readonly Lazy<string> AssetTypeNames = new Lazy<string>(() => string.Join(",", AssetPropertyCodec.TypeTable
      .GetConcreteTypes(typeof(AssetObject)).Where(t => t != typeof(EntityView)).Select(t => t.FullName)));

    /// <summary>Property names of Godot's <c>Resource</c>, which a script sees first and must leave to Godot.</summary>
    static readonly Lazy<HashSet<string>> ResourceProperties = new Lazy<HashSet<string>>(() => new HashSet<string>(
      ClassDB.ClassGetPropertyList(nameof(Resource))
        .Where(p => (p["usage"].AsInt32() & (int)(PropertyUsageFlags.Category | PropertyUsageFlags.Group | PropertyUsageFlags.Subgroup)) == 0)
        .Select(p => p["name"].AsString()),
      StringComparer.Ordinal));

    string _assetType = "";
    long _guid;
    AssetObject _object;

    /// <summary>Properties kept verbatim, by name, in the order they were set. A Godot type, so it survives a reload.</summary>
    GDictionary _kept;

    /// <summary>The codec values across an editor assembly reload.</summary>
    GDictionary _reloadState;

    /// <summary>Errors and warnings reported while the resource has no path yet (<see cref="Report"/>).</summary>
    List<(bool Error, string Message)> _pendingReports;

    /// <summary>
    /// The full name of the asset's type, one of the concrete <see cref="AssetObject"/> types of
    /// <see cref="AssetPropertyCodec.TypeTable"/>. Setting another type creates a new object of it, with this asset's GUID
    /// (a new one if it has none) and the defaults of a new Unity asset (no null nested objects,
    /// <see cref="SimulationConfig.InitMissingDefaults"/>); a file's values are set after it. A name the table does not
    /// know is an error and leaves <see cref="Object"/> null.
    /// </summary>
    [Export]
    public string AssetType {
      get => _assetType;
      set => ChangeType(value ?? "");
    }

    /// <summary>The asset's GUID (<c>AssetGuid.Value</c>), the one in <see cref="Object"/>.</summary>
    [Export(PropertyHint.None, AssetPropertyCodec.GuidHint)]
    public long Guid {
      get => _object?.Guid.Value ?? _guid;
      set {
        _guid = value;
        if (_object != null) {
          _object.Guid = new AssetGuid(value);
        }
      }
    }

    /// <summary>The embedded asset, or null while <see cref="AssetType"/> is empty or unknown.</summary>
    public AssetObject Object => _object;

    /// <summary>A new asset of <paramref name="assetType"/> with a new GUID (<see cref="AssetGuid.NewGuid"/>).</summary>
    /// <exception cref="ArgumentException"><paramref name="assetType"/> is not a concrete asset type of the type table.</exception>
    public static QuantumAsset Create(Type assetType) {
      if (assetType == null) {
        throw new ArgumentNullException(nameof(assetType));
      }
      if (!AssetPropertyCodec.TypeTable.TryResolve(typeof(AssetObject), assetType.FullName, out var resolved) || resolved != assetType) {
        throw new ArgumentException($"{assetType.FullName} is not a concrete asset type of Quantum.Engine or the gameplay assembly.", nameof(assetType));
      }
      return new QuantumAsset { _guid = AssetGuid.NewGuid().Value, AssetType = assetType.FullName };
    }

    public override void _ValidateProperty(GDictionary property) {
      if (property["name"].AsStringName() == PropertyName.AssetType) {
        property["hint"] = (int)PropertyHint.Enum;
        property["hint_string"] = AssetTypeNames.Value;
      }
    }

    public override Godot.Collections.Array<GDictionary> _GetPropertyList() {
      var properties = new Godot.Collections.Array<GDictionary>();
      if (_object != null) {
        AssetPropertyCodec.AppendProperties(_object, "", properties);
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
      if (_kept == null && _object == null) {
        return default;
      }
      var name = property.ToString();
      if (_kept != null && _kept.TryGetValue(name, out var kept)) {
        return kept;
      }
      return _object != null && AssetPropertyCodec.TryGet(_object, name, out var value) ? value : default;
    }

    public override bool _Set(StringName property, Variant value) {
      var name = property.ToString();
      if (IsGodotProperty(name)) {
        return false;
      }
      SetProperty(name, value);
      return true;
    }

    void ISerializationListener.OnBeforeSerialize() {
      _guid = Guid;
      var state = new GDictionary();
      if (_object != null) {
        var properties = new Godot.Collections.Array<GDictionary>();
        AssetPropertyCodec.AppendProperties(_object, "", properties);
        foreach (var property in properties) {
          var name = property["name"].AsString();
          // A kept value survives in _kept and stays in place of the field's own value.
          if (_kept?.ContainsKey(name) != true && AssetPropertyCodec.TryGet(_object, name, out var value)) {
            state[name] = value;
          }
        }
      }
      _reloadState = state;
    }

    void ISerializationListener.OnAfterDeserialize() {
      // Godot restored _assetType, _guid and _kept; the object is rebuilt from them and the saved values.
      var state = _reloadState;
      _reloadState = null;
      var assetType = _assetType;
      _assetType = "";
      _object = null;
      ChangeType(assetType);
      if (state != null) {
        foreach (var (name, value) in state) {
          SetProperty(name.AsString(), value);
        }
      }
      NotifyPropertyListChanged();
    }

    void ChangeType(string name) {
      if (name == _assetType && _object != null) {
        return;
      }
      _guid = Guid;
      _assetType = name;
      _object = null;
      if (name.Length > 0) {
        if (AssetPropertyCodec.TypeTable.TryResolve(typeof(AssetObject), name, out var type)) {
          if (!new AssetGuid(_guid).IsValid) {
            _guid = AssetGuid.NewGuid().Value;
          }
          _object = AssetObject.Create(type);
          _object.Guid = new AssetGuid(_guid);
          ApplyDefaults(_object);
          ApplyKept();
        } else {
          Report(true, $"{nameof(AssetType)}: '{name}' is not a concrete Quantum asset type.");
        }
      }
      NotifyPropertyListChanged();
    }

    /// <summary>
    /// Gives a new object what a new Unity asset has: no null <c>[Serializable]</c> class fields, and Quantum's defaults
    /// where Quantum defines them outside Unity (<see cref="SimulationConfig.InitMissingDefaults"/>; Unity's
    /// <c>Reset</c> overrides are Unity-only). A file's values are set afterwards and replace them.
    /// </summary>
    static void ApplyDefaults(AssetObject asset) {
      AssetPropertyCodec.CreateMissingObjects(asset);
      if (asset is SimulationConfig simulationConfig) {
        simulationConfig.InitMissingDefaults();
      }
    }

    /// <summary>Sets a codec property, or keeps the value verbatim when the codec does not accept it.</summary>
    void SetProperty(string name, Variant value) {
      if (_object != null) {
        switch (AssetPropertyCodec.TrySet(_object, name, value, out var error)) {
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
            Report(false, $"{name}: not a property of {_assetType}; the value is kept as it is.");
            break;
        }
      }
      _kept ??= new GDictionary();
      _kept[name] = value;
    }

    /// <summary>Applies the kept values to a new object; those it accepts are no longer kept.</summary>
    void ApplyKept() {
      if (_kept == null || _kept.Count == 0) {
        return;
      }
      var kept = _kept.ToArray();
      foreach (var (name, value) in kept) {
        var result = AssetPropertyCodec.TrySet(_object, name.AsString(), value, out _);
        if (result is AssetPropertyResult.Set or AssetPropertyResult.ListChanged) {
          _kept.Remove(name);
        }
      }
    }

    /// <summary>
    /// Reports an error or a warning prefixed with the file. While Godot loads a file, the resource has no path yet (it
    /// is set when the load returns), so the report waits for the end of the frame, when the path is known.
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
      // A wrapper disposed before the end of the frame has no path to give.
      var path = IsInstanceValid(this) ? ResourcePath : "";
      var file = string.IsNullOrEmpty(path) ? "QuantumAsset (not saved)" : path;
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

    static bool IsGodotProperty(string name) {
      return name == "script" || name.StartsWith("metadata/", StringComparison.Ordinal) || ResourceProperties.Value.Contains(name);
    }
  }
}
