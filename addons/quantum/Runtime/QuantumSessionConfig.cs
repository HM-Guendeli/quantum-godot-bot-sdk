namespace Quantum {
  using System;
  using System.Linq;
  using Godot;
  using Photon.Deterministic;
  using GDictionary = Godot.Collections.Dictionary;

  /// <summary>
  /// A <see cref="DeterministicSessionConfig"/> as a Godot resource, the counterpart of Unity's
  /// <c>QuantumDeterministicSessionConfigAsset</c>: the config a <see cref="QuantumSessionStarter"/> starts its session
  /// with, embedded in the starter's scene or saved as a <c>.tres</c> that several levels reference. It stores
  /// <see cref="Config"/> as asset codec properties (<c>Config/UpdateFPS</c>, ...; <see cref="AssetPropertyCodec"/>), one
  /// line per value, and the inspector edits them in both cases. <c>Config/InputDelayMax</c> and
  /// <c>Config/InputHardTolerance</c> are read-only: a session uses the values Unity derives at each start
  /// (<see cref="QuantumSessionConfigs.WithDerivedValues"/>). Unity's <c>OverrideHardTolerance</c> is left out.
  /// <para>
  /// A value the codec does not accept (a renamed field, a value out of range) is kept verbatim and written back, so a
  /// file never loses data; the values survive an editor assembly reload (<see cref="ISerializationListener"/>). Not an
  /// <see cref="AssetObject"/>: no GUID, not indexed. Like any Godot resource, one instance is used by one thread at a
  /// time.
  /// </para>
  /// </summary>
  [Tool, GlobalClass]
  public partial class QuantumSessionConfig : Resource, ISerializationListener {
    /// <summary>The prefix of the config's property names, Unity's field name.</summary>
    public const string ConfigPrefix = nameof(Config) + "/";

    /// <summary>The values Unity derives at each start (<see cref="QuantumSessionConfigs"/>), read-only in the inspector.</summary>
    static readonly string[] DerivedProperties = {
      ConfigPrefix + nameof(DeterministicSessionConfig.InputDelayMax),
      ConfigPrefix + nameof(DeterministicSessionConfig.InputHardTolerance),
    };

    /// <summary>Properties kept verbatim, by name, in the order they were set. A Godot type, so it survives a reload.</summary>
    GDictionary _kept;

    /// <summary>The codec values across an editor assembly reload.</summary>
    GDictionary _reloadState;

    /// <summary>The deterministic session config as authored. Replaced by an editor assembly reload.</summary>
    public DeterministicSessionConfig Config { get; private set; } = new DeterministicSessionConfig();

    public override Godot.Collections.Array<GDictionary> _GetPropertyList() {
      var properties = new Godot.Collections.Array<GDictionary>();
      AssetPropertyCodec.AppendProperties(Config, ConfigPrefix, properties);
      foreach (var property in properties) {
        if (Array.IndexOf(DerivedProperties, property["name"].AsString()) >= 0) {
          property["usage"] = property["usage"].AsInt32() | (int)PropertyUsageFlags.ReadOnly;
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
      if (!name.StartsWith(ConfigPrefix, StringComparison.Ordinal)) {
        return default;
      }
      if (_kept != null && _kept.TryGetValue(name, out var kept)) {
        return kept;
      }
      return AssetPropertyCodec.TryGet(Config, name.AsSpan(ConfigPrefix.Length), out var value) ? value : default;
    }

    public override bool _Set(StringName property, Variant value) {
      var name = property.ToString();
      if (!name.StartsWith(ConfigPrefix, StringComparison.Ordinal)) {
        return false;
      }
      SetProperty(name, value);
      return true;
    }

    void ISerializationListener.OnBeforeSerialize() {
      var state = new GDictionary();
      var properties = new Godot.Collections.Array<GDictionary>();
      AssetPropertyCodec.AppendProperties(Config, ConfigPrefix, properties);
      foreach (var property in properties) {
        var name = property["name"].AsString();
        // A kept value survives in _kept and stays in place of the field's own value.
        if (_kept?.ContainsKey(name) != true && AssetPropertyCodec.TryGet(Config, name.AsSpan(ConfigPrefix.Length), out var value)) {
          state[name] = value;
        }
      }
      _reloadState = state;
    }

    void ISerializationListener.OnAfterDeserialize() {
      // Godot restored _kept; the values are rebuilt from the saved state.
      var state = _reloadState;
      _reloadState = null;
      Config = new DeterministicSessionConfig();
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
      switch (AssetPropertyCodec.TrySet(Config, name.AsSpan(ConfigPrefix.Length), value, out var error)) {
        case AssetPropertyResult.Set:
          _kept?.Remove(name);
          return;
        case AssetPropertyResult.ListChanged:
          _kept?.Remove(name);
          NotifyPropertyListChanged();
          return;
        case AssetPropertyResult.Rejected:
          GD.PushError($"{nameof(QuantumSessionConfig)}: {name}: {error}; the value is kept as it is.");
          break;
        default:
          GD.PushWarning($"{nameof(QuantumSessionConfig)}: {name}: not a stored value; the value is kept as it is.");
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
        var result = AssetPropertyCodec.TrySet(Config, name.AsString().AsSpan(ConfigPrefix.Length), value, out _);
        if (result is AssetPropertyResult.Set or AssetPropertyResult.ListChanged) {
          _kept.Remove(name);
        }
      }
    }
  }
}
