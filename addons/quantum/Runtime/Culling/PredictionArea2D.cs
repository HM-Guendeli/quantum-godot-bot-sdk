namespace Quantum {
  using System.Collections.Generic;
  using Godot;
  using Photon.Deterministic;

  /// <summary>
  /// A prediction circle in a 2D game: entities inside stay in prediction, those outside are culled from predicted
  /// frames by Quantum's stock <c>CullingSystem2D</c>, which the game's <see cref="SystemsConfig"/> lists. Drop one per
  /// local player into the scene, typically under that player's camera or character, so it follows by parenting.
  /// <para>
  /// The areas register themselves in <see cref="InTree"/>. Before each <c>Service()</c>, every runner sets Quantum's
  /// single prediction area (<see cref="QuantumGame.SetPredictionArea(FPVector2, FP)"/>) of its game to the circle that
  /// encloses all areas, converted with <see cref="GodotSpace"/> (y flipped, pixels per unit;
  /// <see cref="TryGetPredictionArea"/>), so the area's process priority does not matter and stays the user's; the last
  /// area to leave the tree restores Quantum's default, which culls nothing. Quantum culls with one circle, so several
  /// areas cull less than their union would (<c>docs/upstream-reports/quantum-prediction-culling-callback.md</c>). Use
  /// one kind of area per game: 2D and 3D areas set the same prediction area, and the 3D areas win. Main thread only.
  /// </para>
  /// </summary>
  [GlobalClass]
  public partial class PredictionArea2D : Node2D {
    /// <summary>The areas in the tree, in the order they entered it.</summary>
    internal static readonly List<PredictionArea2D> InTree = new();

    /// <summary>The radius of the circle, in pixels; it scales with the node's larger global axis scale.</summary>
    [Export(PropertyHint.Range, "0,10000,1,or_greater,suffix:px")] public float Radius = 1000;

    public override void _EnterTree() {
      InTree.Add(this);
    }

    public override void _ExitTree() {
      InTree.Remove(this);
      if (InTree.Count == 0) {
        QuantumRunner.ResetPredictionAreas();
      }
    }

    /// <summary>
    /// The circle around all areas in the tree (<see cref="TryGetEnclosingCircle"/>) in Quantum units with y up, which
    /// the runner sets before <c>Service()</c> on Quantum's x-z plane; <see langword="false"/> with no area.
    /// </summary>
    internal static bool TryGetPredictionArea(out FPVector2 center, out FP radius) {
      if (!TryGetEnclosingCircle(out var areaCenter, out var areaRadius)) {
        center = default;
        radius = default;
        return false;
      }
      center = GodotSpace.ToQuantum2D(areaCenter);
      radius = GodotSpace.ToQuantumLength2D(areaRadius);
      return true;
    }

    /// <summary>
    /// The circle around all areas in the tree, in pixels: each area is a circle at its global position whose
    /// <see cref="Radius"/> (as a magnitude) scales with the larger global axis scale, and they are merged one at a
    /// time, each step the smallest circle around the previous one and the next area. That is the smallest enclosing
    /// circle for one or two areas and an enclosing one for more. <see langword="false"/> with no area. Allocates
    /// nothing. The conversion to Quantum uses float math: culling never touches verified frames, so the circle need not
    /// be deterministic.
    /// </summary>
    internal static bool TryGetEnclosingCircle(out Vector2 center, out float radius) {
      center = default;
      radius = 0;
      for (var i = 0; i < InTree.Count; ++i) {
        var transform = InTree[i].GlobalTransform;
        var scale = transform.Scale.Abs();
        var areaCenter = transform.Origin;
        var areaRadius = Mathf.Abs(InTree[i].Radius) * Mathf.Max(scale.X, scale.Y);
        if (i == 0) {
          center = areaCenter;
          radius = areaRadius;
          continue;
        }
        var distance = center.DistanceTo(areaCenter);
        if (distance + areaRadius <= radius) {
          continue;
        }
        if (distance + radius <= areaRadius) {
          center = areaCenter;
          radius = areaRadius;
          continue;
        }
        var merged = (distance + radius + areaRadius) * 0.5f;
        center += (areaCenter - center) * ((merged - radius) / distance);
        radius = merged;
      }
      return InTree.Count > 0;
    }
  }
}
