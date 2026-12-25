namespace Quantum {
  using System;
  using System.Collections.Generic;

  /// <summary>
  /// The entity-reference mode of <see cref="AssetPropertyCodec"/>: passed to its calls, it makes every
  /// <see cref="MapEntityId"/> a Godot <c>NodePath</c> property, and every array, list or packed dictionary keys or values
  /// of them an <c>Array[NodePath]</c>, wherever they sit in the root (fields, struct members, elements, dictionary keys
  /// and values). The paths are stored as authored and never resolved here.
  /// <para>
  /// The object keeps a handle in place of the path: each distinct path is interned once and its <c>RawValue</c> is
  /// <c>-(index + 1)</c>; the empty path is <see cref="MapEntityId.Invalid"/> (0). Equal paths are therefore equal keys, and
  /// a handle is never a valid map entity (<see cref="MapEntityId.IsValid"/> is false), so an object used without
  /// resolving its references never names a wrong entity: Quantum takes it as no entity. Interned paths are never removed; they live as long as the host. One instance per codec root, used by
  /// one thread at a time, like its host.
  /// </para>
  /// </summary>
  public sealed class EntityReferencePaths {
    /// <summary>
    /// The valid types of the <c>NodePath</c> hint, which asks Godot's picker for prototype nodes only (checked in a
    /// windowed editor by T008).
    /// </summary>
    public const string ValidTypes = nameof(QuantumEntityPrototype);

    readonly List<string> _paths = new List<string>();
    readonly Dictionary<string, int> _indices = new Dictionary<string, int>(StringComparer.Ordinal);

    /// <summary>The number of distinct paths interned so far.</summary>
    public int Count => _paths.Count;

    /// <summary>The handle of <paramref name="path"/>: <see cref="MapEntityId.Invalid"/> for an empty path.</summary>
    public MapEntityId GetId(string path) {
      if (string.IsNullOrEmpty(path)) {
        return MapEntityId.Invalid;
      }
      if (!_indices.TryGetValue(path, out var index)) {
        if (_paths.Count == int.MaxValue) {
          throw new InvalidOperationException("Too many distinct entity reference paths.");
        }
        index = _paths.Count;
        _paths.Add(path);
        _indices.Add(path, index);
      }
      return new MapEntityId { RawValue = -(index + 1) };
    }

    /// <summary>
    /// The path of a handle from <see cref="GetId"/>: empty for <see cref="MapEntityId.Invalid"/>, null for a value that is
    /// not a handle of this table (such as a map entity index set by code).
    /// </summary>
    public string GetPath(MapEntityId id) {
      if (id.RawValue == 0) {
        return "";
      }
      var index = -(long)id.RawValue - 1;
      return index >= 0 && index < _paths.Count ? _paths[(int)index] : null;
    }
  }
}
