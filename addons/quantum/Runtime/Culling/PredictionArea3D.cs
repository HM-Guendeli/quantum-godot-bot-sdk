namespace Quantum {
  using System.Collections.Generic;
  using Godot;
  using Photon.Deterministic;

  /// <summary>
  /// A prediction sphere in a 3D game: entities inside stay in prediction, those outside are culled from predicted
  /// frames by Quantum's stock <c>CullingSystem3D</c>, which the game's <see cref="SystemsConfig"/> lists. Drop one per
  /// local player into the scene, typically under that player's camera or character, so it follows by parenting.
  /// <para>
  /// The areas register themselves in <see cref="InTree"/>. Before each <c>Service()</c>, every runner sets Quantum's
  /// single prediction area (<see cref="QuantumGame.SetPredictionArea(FPVector3, FP)"/>) of its game to the sphere that
  /// encloses all areas (<see cref="TryGetPredictionArea"/>), so the area's process priority does not matter and stays
  /// the user's; the last area to leave the tree restores Quantum's default, which culls nothing. Quantum culls with one
  /// sphere, so several areas cull less than their union would
  /// (<c>docs/upstream-reports/quantum-prediction-culling-callback.md</c>). Use one kind of area per game: 2D and 3D
  /// areas set the same prediction area, and the 3D areas win. Main thread only.
  /// </para>
  /// </summary>
  [GlobalClass]
  public partial class PredictionArea3D : Node3D {
    /// <summary>The areas in the tree, in the order they entered it.</summary>
    internal static readonly List<PredictionArea3D> InTree = new();

    /// <summary>The radius of the sphere, in meters; it scales with the node's largest global axis scale.</summary>
    [Export(PropertyHint.Range, "0,1000,0.1,or_greater,suffix:m")] public float Radius = 20;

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
    /// The sphere around all areas in the tree (<see cref="TryGetEnclosingSphere"/>) in Quantum space, which the runner
    /// sets before <c>Service()</c>; <see langword="false"/> with no area.
    /// </summary>
    internal static bool TryGetPredictionArea(out FPVector3 center, out FP radius) {
      if (!TryGetEnclosingSphere(out var areaCenter, out var areaRadius)) {
        center = default;
        radius = default;
        return false;
      }
      center = GodotSpace.ToQuantum(areaCenter);
      radius = FP.FromFloat_UNSAFE(areaRadius);
      return true;
    }

    /// <summary>
    /// The sphere around all areas in the tree, in Godot space: each area is a sphere at its global position whose
    /// <see cref="Radius"/> (as a magnitude) scales with the largest global axis scale, and they are merged one at a
    /// time, each step the smallest sphere around the previous one and the next area. That is the smallest enclosing
    /// sphere for one or two areas and an enclosing one for more. <see langword="false"/> with no area. Allocates
    /// nothing. The conversion to Quantum uses float math (<c>FP.FromFloat_UNSAFE</c>): culling never touches verified
    /// frames, so the sphere need not be deterministic.
    /// </summary>
    internal static bool TryGetEnclosingSphere(out Vector3 center, out float radius) {
      center = default;
      radius = 0;
      for (var i = 0; i < InTree.Count; ++i) {
        var transform = InTree[i].GlobalTransform;
        var scale = transform.Basis.Scale.Abs();
        var areaCenter = transform.Origin;
        var areaRadius = Mathf.Abs(InTree[i].Radius) * Mathf.Max(scale.X, Mathf.Max(scale.Y, scale.Z));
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
