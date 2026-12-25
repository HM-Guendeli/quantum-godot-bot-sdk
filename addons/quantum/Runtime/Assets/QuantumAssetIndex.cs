namespace Quantum {
  using System;
  using Godot;

  /// <summary>
  /// The asset index (DEC-051, DEC-057, DEC-060): plain data that lets the loader, the inspector editors and the view
  /// registry find assets without loading them. It holds no references to asset files, which would load every asset
  /// with the index. Five sections, each a set of index-aligned packed arrays; a list per entry is a count per entry
  /// plus one flat array in entry order.
  /// <list type="bullet">
  /// <item>Assets, written by the index builder: GUID, Quantum path, <c>res://</c> file path, asset type name.</item>
  /// <item>Views, written by the baker: view GUID, scene path, root <c>QuantumEntityView</c> path, its
  /// <c>BindBehaviour</c>, and the nested members' <c>QuantumEntityView</c> paths.</item>
  /// <item>Map entity views, written by the baker: map GUID and the <c>QuantumEntityView</c> path of each map entity,
  /// relative to the level's <c>QuantumMap</c> node, empty when it has none.</item>
  /// <item>Static links, written by the baker: one row per toggleable <c>QuantumStaticCollider</c> of a level (DEC-148),
  /// with the map GUID, the marker's path relative to the level's <c>QuantumMap</c> node and the range of its body's
  /// collider indices; rows sorted by map GUID, in bake order within a map.</item>
  /// <item>Scenes, written by the baker: scene path, pixels per unit (an <c>FP</c> raw value) and the GUIDs of its
  /// outputs. Bake times are per machine, outside the index (DEC-103), so the index changes only when a bake's results
  /// do.</item>
  /// </list>
  /// The game's index is <c>res://QuantumUser/QuantumAssetIndex.tres</c>, committed with the game. Like any Godot resource, one instance is used by one thread at a time.
  /// </summary>
  [Tool]
  public partial class QuantumAssetIndex : Resource {
    /// <summary>The GUID (<c>AssetGuid.Value</c>) of each asset file.</summary>
    [Export] public long[] AssetGuids { get; set; } = Array.Empty<long>();

    /// <summary>The Quantum path of each asset file (<c>AssetObjectIdentifier.Path</c>).</summary>
    [Export] public string[] AssetPaths { get; set; } = Array.Empty<string>();

    /// <summary>The <c>res://</c> path of each asset file.</summary>
    [Export] public string[] AssetFiles { get; set; } = Array.Empty<string>();

    /// <summary>The full type name of each asset, resolved only through <c>QuantumTypeTable</c>.</summary>
    [Export] public string[] AssetTypes { get; set; } = Array.Empty<string>();

    /// <summary>The GUID of each view (an <c>EntityView</c> asset without a file).</summary>
    [Export] public long[] ViewGuids { get; set; } = Array.Empty<long>();

    /// <summary>The <c>res://</c> path of each view's scene.</summary>
    [Export] public string[] ViewScenes { get; set; } = Array.Empty<string>();

    /// <summary>The node path of each view's root <c>QuantumEntityView</c>, relative to the scene root.</summary>
    [Export] public string[] ViewRoots { get; set; } = Array.Empty<string>();

    /// <summary>The <c>BindBehaviour</c> of each view's root <c>QuantumEntityView</c>.</summary>
    [Export] public int[] ViewBindBehaviours { get; set; } = Array.Empty<int>();

    /// <summary>How many entries of <see cref="ViewNested"/> belong to each view.</summary>
    [Export] public int[] ViewNestedCounts { get; set; } = Array.Empty<int>();

    /// <summary>The nested members' <c>QuantumEntityView</c> paths of every view, in view order, index-aligned with <c>EntityPrototype.Nested</c>.</summary>
    [Export] public string[] ViewNested { get; set; } = Array.Empty<string>();

    /// <summary>The GUID of each baked map.</summary>
    [Export] public long[] MapGuids { get; set; } = Array.Empty<long>();

    /// <summary>How many entries of <see cref="MapEntityViews"/> belong to each map.</summary>
    [Export] public int[] MapEntityViewCounts { get; set; } = Array.Empty<int>();

    /// <summary>The <c>QuantumEntityView</c> path of each map entity of every map, in map order, index-aligned with <c>Map.MapEntities</c>.</summary>
    [Export] public string[] MapEntityViews { get; set; } = Array.Empty<string>();

    /// <summary>The map GUID of each static link.</summary>
    [Export] public long[] StaticLinkMaps { get; set; } = Array.Empty<long>();

    /// <summary>The <c>QuantumStaticCollider</c> path of each static link, relative to its level's <c>QuantumMap</c> node.</summary>
    [Export] public string[] StaticLinkMarkers { get; set; } = Array.Empty<string>();

    /// <summary>The collider index of the first static of each static link's body.</summary>
    [Export] public int[] StaticLinkFirsts { get; set; } = Array.Empty<int>();

    /// <summary>How many statics each static link's body baked into.</summary>
    [Export] public int[] StaticLinkCounts { get; set; } = Array.Empty<int>();

    /// <summary>The <c>res://</c> path of each baked scene.</summary>
    [Export] public string[] ScenePaths { get; set; } = Array.Empty<string>();

    /// <summary>The pixels-per-unit setting each scene was baked with, as an <c>FP</c> raw value.</summary>
    [Export] public long[] ScenePixelsPerUnit { get; set; } = Array.Empty<long>();

    /// <summary>How many entries of <see cref="SceneOutputs"/> belong to each scene.</summary>
    [Export] public int[] SceneOutputCounts { get; set; } = Array.Empty<int>();

    /// <summary>The GUIDs of every scene's outputs, in scene order.</summary>
    [Export] public long[] SceneOutputs { get; set; } = Array.Empty<long>();

    /// <summary>
    /// Whether every section's arrays are index-aligned and every count list matches its flat array: false for a file
    /// that was edited by hand or merged badly. <paramref name="error"/> names the first mismatch.
    /// </summary>
    public bool IsConsistent(out string error) {
      error = FirstMismatch(nameof(AssetGuids), AssetGuids.Length, AssetPaths.Length, AssetFiles.Length, AssetTypes.Length)
        ?? FirstMismatch(nameof(ViewGuids), ViewGuids.Length, ViewScenes.Length, ViewRoots.Length, ViewBindBehaviours.Length, ViewNestedCounts.Length)
        ?? CountMismatch(nameof(ViewNestedCounts), ViewNestedCounts, ViewNested.Length)
        ?? FirstMismatch(nameof(MapGuids), MapGuids.Length, MapEntityViewCounts.Length)
        ?? CountMismatch(nameof(MapEntityViewCounts), MapEntityViewCounts, MapEntityViews.Length)
        ?? FirstMismatch(nameof(StaticLinkMaps), StaticLinkMaps.Length, StaticLinkMarkers.Length, StaticLinkFirsts.Length, StaticLinkCounts.Length)
        ?? FirstMismatch(nameof(ScenePaths), ScenePaths.Length, ScenePixelsPerUnit.Length, SceneOutputCounts.Length)
        ?? CountMismatch(nameof(SceneOutputCounts), SceneOutputCounts, SceneOutputs.Length);
      return error == null;
    }

    static string FirstMismatch(string section, params int[] lengths) {
      foreach (var length in lengths) {
        if (length != lengths[0]) {
          return $"the arrays of the section of {section} differ in length";
        }
      }
      return null;
    }

    static string CountMismatch(string counts, int[] values, int flatLength) {
      long sum = 0;
      foreach (var count in values) {
        if (count < 0) {
          return $"{counts} holds a negative count";
        }
        sum += count;
      }
      return sum == flatLength ? null : $"{counts} does not add up to the length of its flat array";
    }
  }
}
