#if TOOLS
namespace Quantum.Editor {
  using Photon.Deterministic;

  /// <summary>
  /// Unity's scaling of the shape configs of an entity prototype's own collider and body (<c>QuantumEntityPrototype</c>
  /// <c>ScaleShapeConfig2D/3D</c>): sizes scale with the absolute scale per axis (a sphere or circle with the largest,
  /// a 3D capsule's radius with the largest axis across its direction), position offsets with the signed scale, and a
  /// config marked <c>IsScaledBySourceCollider</c> is left as it is. Sizes below zero become zero, as Unity's
  /// <c>PreSerialize</c> clamps them. The scale is the entity node's global scale rounded to the nearest FP (Unity's
  /// <c>ToRoundedFPVector3</c>), so a scale of one is exact. Used by the baker; the gizmos draw the stored values in the
  /// entity node's local space. Pure functions.
  /// </summary>
  internal static class PhysicsShapeScaling {
    /// <summary>A scaled copy of <paramref name="from"/>, or null when it is null.</summary>
    public static Shape3DConfig Scale(Shape3DConfig from, FPVector3 scale) {
      if (from == null) {
        return null;
      }
      var to = new Shape3DConfig();
      Shape3DConfig.Copy(from, to);
      var entry = new Shape3DConfig.CompoundShapeData3D(to);
      Scale(ref entry, scale);
      entry.CopyToConfig(to);
      if (to.CompoundShapes != null) {
        for (var i = 0; i < to.CompoundShapes.Length; ++i) {
          Scale(ref to.CompoundShapes[i], scale);
        }
      }
      return to;
    }

    /// <summary>A scaled copy of <paramref name="from"/>, or null when it is null.</summary>
    public static Shape2DConfig Scale(Shape2DConfig from, FPVector2 scale) {
      if (from == null) {
        return null;
      }
      var to = new Shape2DConfig();
      Shape2DConfig.Copy(from, to);
      var entry = new Shape2DConfig.CompoundShapeData2D(to);
      Scale(ref entry, scale);
      entry.CopyToConfig(to);
      if (to.CompoundShapes != null) {
        for (var i = 0; i < to.CompoundShapes.Length; ++i) {
          Scale(ref to.CompoundShapes[i], scale);
        }
      }
      return to;
    }

    /// <summary>The factor of a 3D capsule's radius: the largest absolute scale across its direction.</summary>
    static FP CapsuleRadiusScale(CapsuleDirection3D direction, FPVector3 absScale) {
      return direction switch {
        CapsuleDirection3D.X => FPMath.Max(absScale.Y, absScale.Z),
        CapsuleDirection3D.Z => FPMath.Max(absScale.X, absScale.Y),
        _ => FPMath.Max(absScale.X, absScale.Z),
      };
    }

    /// <summary>The factor of a 3D capsule's height: the absolute scale along its direction.</summary>
    static FP CapsuleHeightScale(CapsuleDirection3D direction, FPVector3 absScale) {
      return direction switch {
        CapsuleDirection3D.X => absScale.X,
        CapsuleDirection3D.Z => absScale.Z,
        _ => absScale.Y,
      };
    }

    static void Scale(ref Shape3DConfig.CompoundShapeData3D shape, FPVector3 scale) {
      if (shape.IsScaledBySourceCollider) {
        scale = FPVector3.One;
      }
      var abs = FPVector3.Abs(scale);
      shape.BoxExtents = new FPVector3(Size(shape.BoxExtents.X) * abs.X, Size(shape.BoxExtents.Y) * abs.Y, Size(shape.BoxExtents.Z) * abs.Z);
      shape.SphereRadius = Size(shape.SphereRadius) * FPMath.Max(abs.X, FPMath.Max(abs.Y, abs.Z));
      shape.CapsuleRadius = Size(shape.CapsuleRadius) * CapsuleRadiusScale(shape.CapsuleDirection, abs);
      shape.CapsuleHeight = Size(shape.CapsuleHeight) * CapsuleHeightScale(shape.CapsuleDirection, abs);
      shape.PositionOffset = new FPVector3(shape.PositionOffset.X * scale.X, shape.PositionOffset.Y * scale.Y, shape.PositionOffset.Z * scale.Z);
    }

    static void Scale(ref Shape2DConfig.CompoundShapeData2D shape, FPVector2 scale) {
      if (shape.IsScaledBySourceCollider) {
        scale = FPVector2.One;
      }
      var abs = FPVector2.Abs(scale);
      shape.BoxExtents = new FPVector2(Size(shape.BoxExtents.X) * abs.X, Size(shape.BoxExtents.Y) * abs.Y);
      shape.CircleRadius = Size(shape.CircleRadius) * FPMath.Max(abs.X, abs.Y);
      shape.EdgeExtent = Size(shape.EdgeExtent) * abs.X;
      shape.CapsuleSize = new FPVector2(Size(shape.CapsuleSize.X) * abs.X, Size(shape.CapsuleSize.Y) * abs.Y);
      shape.PositionOffset = new FPVector2(shape.PositionOffset.X * scale.X, shape.PositionOffset.Y * scale.Y);
    }

    static FP Size(FP value) => FPMath.Max(value, FP._0);
  }
}
#endif
