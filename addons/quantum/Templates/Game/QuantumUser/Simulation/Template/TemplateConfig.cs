namespace Quantum {
  using System;
  using Photon.Deterministic;

  /// <summary>
  /// The template game's settings, one asset per variant (<c>Template/Assets/TemplateConfig2D.tres</c> and
  /// <c>TemplateConfig3D.tres</c>), named by <see cref="RuntimeConfig.TemplateConfig"/>. The character view is the GUID of
  /// a view scene, the coin prototype the GUID of a baked entity prototype; the area and the distances are in Quantum units (2D: 100
  /// pixels each, <c>quantum/2d/pixels_per_unit</c>).
  /// </summary>
  public class TemplateConfig : AssetObject {
    /// <summary>The view of a player's character.</summary>
    public AssetRef<EntityView> CharacterView;

    /// <summary>The coin entity prototype (<c>Template/Views/Coin2D.tscn</c> or <c>Coin3D.tscn</c>): its components and its view.</summary>
    public AssetRef<EntityPrototype> CoinPrototype;

    /// <summary>Units per second at a full <c>Move</c> input.</summary>
    public FP CharacterSpeed = 4;

    /// <summary>
    /// Half the size of the area around the origin where coins appear, inside the level's walls: in 2D (x, y), in 3D (x, z)
    /// on the ground.
    /// </summary>
    public FPVector2 ArenaExtents = new FPVector2(5, 3);

    /// <summary>Seconds between two coins.</summary>
    public FP CoinInterval = 1;

    /// <summary>How close a character's position must come to a coin's to collect it.</summary>
    public FP PickupRadius = FP._0_50;

    /// <summary>The config the frame's <see cref="RuntimeConfig.TemplateConfig"/> names.</summary>
    /// <exception cref="InvalidOperationException">It names no <see cref="TemplateConfig"/>.</exception>
    public static TemplateConfig Of(Frame f) {
      return f.FindAsset(f.RuntimeConfig.TemplateConfig)
        ?? throw new InvalidOperationException($"RuntimeConfig.{nameof(RuntimeConfig.TemplateConfig)} names no {nameof(TemplateConfig)} asset ({f.RuntimeConfig.TemplateConfig}).");
    }
  }
}
