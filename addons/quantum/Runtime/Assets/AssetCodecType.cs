namespace Quantum {
  using System;
  using System.Collections.Concurrent;
  using System.Collections.Generic;
  using Godot;

  /// <summary>
  /// The codec's model of one type: its serialized fields (<see cref="SerializedFields"/>) in order, with a lookup by
  /// name. Built once per type and cached; fields declared by <see cref="AssetObject"/> itself (its
  /// <c>Identifier</c>) are left out, because <see cref="QuantumAsset"/> stores the GUID itself and the loader sets the
  /// path. Thread-safe: built under a lock, immutable afterwards. The cache is a static of the game assembly that holds
  /// types of its own load context only, so it is unloaded with it (PL section 8).
  /// </summary>
  internal sealed class AssetCodecType {
    static readonly ConcurrentDictionary<Type, AssetCodecType> Cache = new ConcurrentDictionary<Type, AssetCodecType>();
    static readonly object BuildLock = new object();

    public readonly Type Type;

    /// <summary>The fields the codec stores, in <see cref="SerializedFields"/> order; unsupported ones are left out.</summary>
    public readonly AssetCodecField[] Fields;

    readonly Dictionary<string, AssetCodecField>.AlternateLookup<ReadOnlySpan<char>> _byName;

    AssetCodecType(Type type) {
      Type = type;
      var fields = new List<AssetCodecField>();
      var byName = new Dictionary<string, AssetCodecField>(StringComparer.Ordinal);
      foreach (var info in SerializedFields.Of(type)) {
        if (info.DeclaringType == typeof(AssetObject)) {
          continue;
        }
        var field = new AssetCodecField(info, AssetPropertyCodec.TypeTable);
        if (field.Kind == AssetCodecFieldKind.Unsupported) {
          GD.PushError($"Quantum: the field {type.FullName}.{field.Name} ({field.FieldType.FullName ?? field.FieldType.Name}) cannot be stored in a Godot resource and is left out: {field.Problem}.");
          continue;
        }
        fields.Add(field);
        byName.Add(field.Name, field);
      }
      Fields = fields.ToArray();
      _byName = byName.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    /// <summary>The model of <paramref name="type"/>, built on first use.</summary>
    public static AssetCodecType Of(Type type) {
      if (Cache.TryGetValue(type, out var model)) {
        return model;
      }
      lock (BuildLock) {
        if (!Cache.TryGetValue(type, out model)) {
          model = new AssetCodecType(type);
          Cache.TryAdd(type, model);
        }
        return model;
      }
    }

    /// <summary>The stored field called <paramref name="name"/>, or null.</summary>
    public AssetCodecField Find(ReadOnlySpan<char> name) {
      return _byName.TryGetValue(name, out var field) ? field : null;
    }
  }
}
