#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;

  /// <summary>
  /// What <see cref="QuantumSceneBaker"/> read from one scene file, before it is applied to the asset index: whether the
  /// scene is recorded at all, its bake time, its views and its output assets, or the errors that stop its bake. Owns
  /// the output assets and disposes them. Editor main thread.
  /// </summary>
  internal sealed class QuantumSceneBake : IDisposable {
    public QuantumSceneBake(string scenePath) {
      ScenePath = scenePath;
    }

    /// <summary>The scene's path, as it is recorded.</summary>
    public string ScenePath { get; }

    /// <summary>
    /// Whether the scene gets a record: it has a root <see cref="QuantumEntityView"/>, a <see cref="QuantumMap"/> or a
    /// root prototype node. False for a missing file or a scene that is not baked: applying the bake removes the scene's record.
    /// </summary>
    public bool IsRecorded { get; set; }

    /// <summary>
    /// The newest modification time (seconds since the Unix epoch) of the scene file and its dependencies, followed
    /// recursively, when it was read: the scene's bake time, kept per machine (<see cref="QuantumBakeTimes"/>).
    /// </summary>
    public long BakeTime { get; set; }

    /// <summary>
    /// The project setting <see cref="GodotSpace.PixelsPerUnitSetting"/> as an <c>FP</c> raw value when the scene was read:
    /// its 2D values are converted with it, and its record holds it.
    /// </summary>
    public long PixelsPerUnit { get; set; }

    /// <summary>The views of the scene's view entries.</summary>
    public List<QuantumBakedView> Views { get; } = new();

    /// <summary>
    /// The <c>MapGuid</c> of the level's <see cref="QuantumMap"/>, whose map entity views are <see cref="MapEntityViews"/>
    /// and toggleable statics <see cref="StaticLinks"/>.
    /// </summary>
    public long MapGuid { get; set; }

    /// <summary>
    /// A level's map entity views: each map entity's <see cref="QuantumEntityView"/> path relative to the
    /// <see cref="QuantumMap"/> node, empty when it has none, index-aligned with <c>Map.MapEntities</c>. Empty for a
    /// scene that is no level or has no map entities.
    /// </summary>
    public List<string> MapEntityViews { get; } = new();

    /// <summary>A level's toggleable statics (<see cref="StaticsBaker"/>), in bake order; empty for a scene that is no level or has none.</summary>
    public List<QuantumStaticLink> StaticLinks { get; } = new();

    /// <summary>The scene's output assets, each written to <c>Baked/&lt;GUID&gt;.tres</c>; disposed with the bake.</summary>
    public List<QuantumAsset> Outputs { get; } = new();

    /// <summary>Errors that stop this scene's bake, each naming the scene; its previous record and outputs stay.</summary>
    public List<string> Errors { get; } = new();

    /// <summary>Warnings about the scene, each naming it; they do not stop its bake.</summary>
    public List<string> Warnings { get; } = new();

    public void Dispose() {
      foreach (var output in Outputs) {
        output.Dispose();
      }
      Outputs.Clear();
    }
  }
}
#endif
