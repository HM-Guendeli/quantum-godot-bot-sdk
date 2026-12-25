namespace Quantum {
  using Godot;

  /// <summary>
  /// A level found by the <see cref="EntityViewManager"/> for a map: its <see cref="QuantumMap"/> node and its map entity
  /// views, resolved once (manager bookkeeping). The manager keeps two, so the verified and the predicted frame can play
  /// different maps during a map change without the level being found again in every pass. Main thread.
  /// </summary>
  internal sealed class MapEntityLevel {
    /// <summary>The level's <see cref="QuantumMap"/> node, or <see langword="null"/> while none is held.</summary>
    public QuantumMap MapNode { get; private set; }

    /// <summary>The map GUID the level was found for: the frame's map or a dynamic map's source map.</summary>
    public AssetGuid Map { get; private set; }

    /// <summary>The level's map entity views, index-aligned with <c>Map.MapEntities</c>; null where an entity has none.</summary>
    public QuantumEntityView[] Views { get; private set; }

    /// <summary>Hide the level's views no entity bound after this update's passes (the level was just found).</summary>
    public bool HideOrphans;

    /// <summary>An out-of-range <see cref="MapEntityLink.Index"/> was logged for this level.</summary>
    public bool IndexErrorLogged;

    /// <summary>Whether this is the level of <paramref name="map"/>, still in the tree.</summary>
    public bool Holds(AssetGuid map) {
      return MapNode != null && map == Map && GodotObject.IsInstanceValid(MapNode) && MapNode.IsInsideTree() && MapNode.MapGuid == map.Value;
    }

    /// <summary>Holds <paramref name="node"/>, the level of <paramref name="map"/>, with its resolved <paramref name="views"/>.</summary>
    public void Set(QuantumMap node, AssetGuid map, QuantumEntityView[] views) {
      MapNode = node;
      Map = map;
      Views = views;
      HideOrphans = true;
      IndexErrorLogged = false;
    }

    /// <summary>Holds no level.</summary>
    public void Clear() {
      MapNode = null;
      Map = default;
      Views = null;
      HideOrphans = false;
      IndexErrorLogged = false;
    }
  }
}
