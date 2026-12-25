namespace Quantum {
  using System;
  using System.Collections.Generic;
  using Godot;
  using Photon.Deterministic;

  /// <summary>
  /// The node that makes a scene a level (AB "Scene authoring nodes"): it holds the GUIDs of the level's baked
  /// <see cref="Quantum.Map"/> and of its mesh-triangle <see cref="BinaryData"/>, and Unity's map settings without the
  /// navmesh part (DEC-009) and without <c>CompressSceneMesh</c>, with Unity's defaults (<c>QuantumMapDataSettings</c>).
  /// The baker copies the settings into the <c>Map</c> as Unity's <c>Apply</c> does (<see cref="Apply"/>) and adds the
  /// level's statics, of every static body or of the marked ones (<see cref="StaticBakeMode"/>). The editor plugin
  /// gives an invalid GUID a new one right before the scene is saved, for the map nodes the scene owns; a level instanced in another scene keeps the GUIDs of its own file.
  /// <para>
  /// The node stays in exported scenes: <see cref="QuantumSessionStarter.Map"/> names it, and <see cref="Find"/> finds
  /// a level's node by its map GUID. Every node in the tree is in a static list, added in <see cref="_EnterTree"/> and
  /// removed in <see cref="_ExitTree"/>. Main thread only.
  /// </para>
  /// <para>
  /// At runtime it follows the level's toggleable statics (DEC-148): on each view update the
  /// <see cref="EntityViewManager"/> passes it the predicted frame while that frame plays this map (the baked map, never
  /// a dynamic map made from it); it reads the enabled state of each <see cref="QuantumStaticCollider"/>'s statics,
  /// shows or hides the marker's visual and emits its signal when the state changed (<see cref="UpdateStatics"/>).
  /// <see cref="IsStaticEnabled"/> gives the state shown, for code that starts later.
  /// </para>
  /// </summary>
  [Tool, GlobalClass]
  public partial class QuantumMap : Node {
    /// <summary>The nodes in the tree, in the order they entered it.</summary>
    static readonly List<QuantumMap> InTree = new();

    /// <summary>The registry the static links were resolved from (<see cref="UpdateStatics"/>), or null before the first update.</summary>
    QuantumAssetDB _linkRegistry;

    /// <summary>The level's toggleable statics, in bake order, and by marker.</summary>
    StaticColliderLink[] _links = Array.Empty<StaticColliderLink>();
    readonly Dictionary<QuantumStaticCollider, StaticColliderLink> _linksByMarker = new();

    /// <summary>The GUID (<c>AssetGuid.Value</c>) of the baked <see cref="Quantum.Map"/>.</summary>
    [Export(PropertyHint.None, AssetPropertyCodec.GuidHint)]
    public long MapGuid { get; set; }

    /// <summary>
    /// The GUID of the <see cref="BinaryData"/> with the level's mesh triangles, which the map references; baked only when
    /// the level has mesh statics.
    /// </summary>
    [Export(PropertyHint.None, AssetPropertyCodec.GuidHint)]
    public long MeshDataGuid { get; set; }

    /// <summary><see cref="Quantum.Map.UserAsset"/>: an optional asset the map is associated with.</summary>
    [Export(PropertyHint.None, AssetPropertyCodec.AssetRefHintPrefix + "Quantum.AssetObject")]
    public long UserAsset { get; set; }

    /// <summary><see cref="Quantum.Map.WorldSize"/>: the physics world's size along the bucketing axis.</summary>
    [Export]
    public int WorldSize { get; set; } = 256;

    /// <summary><see cref="Quantum.Map.BucketsCount"/>: the broad phase's buckets.</summary>
    [Export]
    public int BucketsCount { get; set; } = 16;

    /// <summary><see cref="Quantum.Map.BucketsSubdivisions"/>: the subdivisions of each bucket for queries.</summary>
    [Export]
    public int BucketsSubdivisions { get; set; } = 8;

    /// <summary><see cref="Quantum.Map.BucketingAxis"/>.</summary>
    [Export]
    public PhysicsCommon.BucketAxis BucketingAxis { get; set; } = PhysicsCommon.BucketAxis.X;

    /// <summary><see cref="Quantum.Map.SortingAxis"/>.</summary>
    [Export]
    public PhysicsCommon.SortAxis SortingAxis { get; set; } = PhysicsCommon.SortAxis.Y;

    /// <summary><see cref="Quantum.Map.SceneMeshCellSize"/> as an <c>FP</c> raw value: the cell size of the 3D triangle grid.</summary>
    [Export(PropertyHint.None, AssetPropertyCodec.FpHint)]
    public long SceneMeshCellSize { get; set; } = FP._4.RawValue;

    /// <summary>
    /// Which of the level's bodies bake into statics (DEC-148): every <c>StaticBody2D/3D</c> and <c>Area2D/3D</c>
    /// (<see cref="QuantumStaticBakeMode.All"/>, the default), or only those with a <see cref="QuantumStaticCollider"/>
    /// child. A bake setting only; the <c>Map</c> has no such field.
    /// </summary>
    [Export]
    public QuantumStaticBakeMode StaticBakeMode { get; set; } = QuantumStaticBakeMode.All;

    /// <summary>
    /// The node in the tree whose <see cref="MapGuid"/> is <paramref name="map"/>, or <see langword="null"/>. Of two such
    /// nodes, the one that entered the tree first. Main thread.
    /// </summary>
    public static QuantumMap Find(AssetGuid map) {
      foreach (var node in InTree) {
        if (node.MapGuid == map.Value) {
          return node;
        }
      }
      return null;
    }

    /// <summary>
    /// Adds the node to the nodes <see cref="Find"/> searches; a valid GUID another node in the tree has is an error (an
    /// invalid one is a level not saved yet).
    /// </summary>
    public override void _EnterTree() {
      var other = MapGuid != 0 ? Find(new AssetGuid(MapGuid)) : null;
      if (other != null) {
        GD.PushError($"QuantumMap '{GetPath()}': its map GUID {new AssetGuid(MapGuid).ToString(false)} is also the GUID of the QuantumMap '{other.GetPath()}' in the tree, which QuantumMap.Find returns; give one of the levels a new GUID (\"New\" in the inspector) and bake it.");
      }
      InTree.Add(this);
    }

    /// <summary>Removes the node from the nodes <see cref="Find"/> searches.</summary>
    public override void _ExitTree() {
      InTree.Remove(this);
    }

    /// <summary>
    /// Whether the toggleable static of <paramref name="marker"/> is enabled, as the level shows it: in the predicted
    /// frame of the last view update, the marker's start state before the level's first update. An immutable static is
    /// always enabled. The state changes when the marker emits <see cref="QuantumStaticCollider.EnabledChanged"/>, so
    /// code that starts later reads it here once and follows the signal from then on. Main thread.
    /// </summary>
    /// <exception cref="ArgumentException">After the first update, a toggleable marker the bake did not link to this level.</exception>
    public bool IsStaticEnabled(QuantumStaticCollider marker) {
      if (marker == null) {
        throw new ArgumentNullException(nameof(marker));
      }
      if (_linksByMarker.TryGetValue(marker, out var link)) {
        return link.Enabled;
      }
      if (_linkRegistry != null && marker.MutableMode != PhysicsCommon.StaticColliderMutableMode.Immutable) {
        throw new ArgumentException($"QuantumMap '{GetPath()}': the QuantumStaticCollider '{marker.GetPath()}' is no toggleable static of this level's bake; ask its own level, or bake the level again.", nameof(marker));
      }
      return marker.StartsEnabled;
    }

    /// <summary>
    /// Follows the level's toggleable statics in <paramref name="frame"/>, which plays this map: each linked marker is
    /// enabled while any of its body's statics is enabled; its visual is shown and its signal emitted when that changed.
    /// While the frame's physics engine does not track the map yet (no physics update ran on it, or the game has no
    /// physics system of the body's kind), a static has the start state the bake gave it. The links are read from
    /// <paramref name="registry"/>'s asset index the first time and again for another registry; a missing marker or
    /// visual is logged then, once. Called by the <see cref="EntityViewManager"/> on each view update; signal handlers
    /// may run game code. Allocates nothing once the links are resolved.
    /// </summary>
    internal unsafe void UpdateStatics(Frame frame, QuantumAssetDB registry) {
      if (registry != _linkRegistry) {
        ResolveStatics(registry);
      }
      var links = _links;
      if (links.Length == 0) {
        return;
      }
      var map = frame.Map;
      var mapGuid = frame.MapAssetRef.Id;
      var state3D = &frame.Global->PhysicsState3D.MapStaticCollidersState;
      var state2D = &frame.Global->PhysicsState2D.MapStaticCollidersState;
      for (var i = 0; i < links.Length; ++i) {
        var link = links[i];
        if (!IsInstanceValid(link.Marker)) {
          continue;
        }
        var count = link.Is3D ? map.StaticColliders3D?.Length ?? 0 : map.StaticColliders2D?.Length ?? 0;
        var end = link.FirstIndex + link.IndexCount;
        if (end > count) {
          if (!link.RangeErrorLogged) {
            link.RangeErrorLogged = true;
            Log.Error(StaticRangeMessage(GetPath(), link.Marker.GetPath(), link.FirstIndex, link.IndexCount, count));
          }
          continue;
        }
        var state = link.Is3D ? state3D : state2D;
        bool enabled;
        if (state->TrackedMap.Id == mapGuid && state->StaticCollidersCount == count) {
          enabled = false;
          for (var index = link.FirstIndex; index < end && !enabled; ++index) {
            enabled = state->IsStaticColliderEnabled(frame.Heap, index);
          }
        } else {
          var mode = link.Is3D ? map.StaticColliders3D[link.FirstIndex].StaticData.MutableMode : map.StaticColliders2D[link.FirstIndex].StaticData.MutableMode;
          enabled = mode != PhysicsCommon.StaticColliderMutableMode.ToggleableStartOff;
        }
        Show(link, enabled);
      }
    }

    /// <summary>Writes the visual when the state changed or was never written, then emits the signal when it changed.</summary>
    static void Show(StaticColliderLink link, bool enabled) {
      var changed = enabled != link.Enabled;
      if (!changed && link.Shown) {
        return;
      }
      link.Enabled = enabled;
      link.Shown = true;
      switch (link.Visual) {
        case Node3D node when IsInstanceValid(node):
          node.Visible = enabled;
          break;
        case CanvasItem item when IsInstanceValid(item):
          item.Visible = enabled;
          break;
      }
      if (changed) {
        link.Marker.EmitSignal(QuantumStaticCollider.SignalName.EnabledChanged, enabled);
      }
    }

    /// <summary>
    /// Builds the links of this map from <paramref name="registry"/>: each row's marker, resolved relative to this node,
    /// with its visual when it toggles one. A row that reaches no marker is logged and skipped; a toggled visual that is
    /// no <c>Node3D</c> or <c>CanvasItem</c> is logged, and its marker still signals.
    /// </summary>
    void ResolveStatics(QuantumAssetDB registry) {
      _linkRegistry = registry;
      _linksByMarker.Clear();
      var rows = registry.GetStaticLinks(new AssetGuid(MapGuid));
      var links = new List<StaticColliderLink>(rows.Length);
      foreach (var row in rows) {
        QuantumStaticCollider marker;
        using (var path = new NodePath(row.Marker)) {
          marker = GetNodeOrNull(path) as QuantumStaticCollider;
        }
        if (marker == null || _linksByMarker.ContainsKey(marker)) {
          Log.Error(StaticMarkerMessage(GetPath(), row.Marker));
          continue;
        }
        Node visual = null;
        if (marker.ToggleVisual) {
          visual = marker.VisualNode();
          if (visual == null) {
            Log.Error(StaticVisualMessage(marker.GetPath(), marker.Visual));
          }
        }
        var link = new StaticColliderLink(marker, visual, marker.GetParent() is CollisionObject3D, row.FirstIndex, row.IndexCount);
        links.Add(link);
        _linksByMarker.Add(marker, link);
      }
      _links = links.ToArray();
    }

    internal static string StaticMarkerMessage(NodePath map, string marker) {
      return $"QuantumMap '{map}': the asset index links a toggleable static to {marker}, which is no QuantumStaticCollider of the level; no visual or signal follows it. Bake the level again.";
    }

    internal static string StaticVisualMessage(NodePath marker, NodePath visual) {
      return $"QuantumStaticCollider '{marker}': the Visual '{visual}' reaches no Node3D or CanvasItem, so nothing is shown or hidden; the signal is still emitted. Pick the visual, or leave Visual empty for the body.";
    }

    internal static string StaticRangeMessage(NodePath map, NodePath marker, int first, int count, int statics) {
      return $"QuantumMap '{map}': the QuantumStaticCollider '{marker}' is linked to the statics {first} to {first + count - 1}, but the frame's map has {statics}; it does not follow the simulation. Bake the level again.";
    }

    /// <summary>
    /// Copies the settings into <paramref name="map"/>, as Unity's <c>QuantumMapDataSettings.Apply</c> does without the
    /// navmesh grid fields, which keep the values a new map has.
    /// </summary>
    internal void Apply(Map map) {
      map.UserAsset = new AssetRef(new AssetGuid(UserAsset));
      map.WorldSize = WorldSize;
      map.BucketsCount = BucketsCount;
      map.BucketsSubdivisions = BucketsSubdivisions;
      map.BucketingAxis = BucketingAxis;
      map.SortingAxis = SortingAxis;
      map.SceneMeshCellSize = FP.FromRaw(SceneMeshCellSize);
    }
  }
}
