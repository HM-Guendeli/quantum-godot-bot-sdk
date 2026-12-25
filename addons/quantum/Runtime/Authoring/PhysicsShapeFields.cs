namespace Quantum {
  /// <summary>
  /// Which fields of a <c>Shape2DConfig</c> or <c>Shape3DConfig</c> (and their compound entries) the inspector shows for
  /// a shape type, Unity's <c>ShapeConfigDrawer.GetPropertyLabel</c> rules: the size fields of the type, the position
  /// offset, the rotation offset where the shape turns, the user tag, and the entries of a compound. The others stay
  /// stored. <c>CapsuleDirection</c> and <c>IsScaledBySourceCollider</c> are never shown, as in Unity. Also which shape
  /// types a dynamic entity can have. Pure functions.
  /// </summary>
  internal static class PhysicsShapeFields {
    /// <summary>Whether the 2D field <paramref name="field"/> is shown for <paramref name="type"/>.</summary>
    public static bool IsShown(string field, Shape2DType type) {
      switch (field) {
        case nameof(Shape2DConfig.ShapeType):
          return true;
        case nameof(Shape2DConfig.PositionOffset):
        case nameof(Shape2DConfig.UserTag):
          return type is not (Shape2DType.None or Shape2DType.Compound);
        case nameof(Shape2DConfig.RotationOffset):
          return type is not (Shape2DType.None or Shape2DType.Compound or Shape2DType.Circle);
        case nameof(Shape2DConfig.CircleRadius):
          return type == Shape2DType.Circle;
        case nameof(Shape2DConfig.PolygonCollider):
          return type == Shape2DType.Polygon;
        case nameof(Shape2DConfig.BoxExtents):
          return type == Shape2DType.Box;
        case nameof(Shape2DConfig.EdgeExtent):
          return type == Shape2DType.Edge;
        case nameof(Shape2DConfig.CapsuleSize):
          return type == Shape2DType.Capsule;
        case nameof(Shape2DConfig.CompoundShapes):
        case nameof(Shape2DConfig.IsPersistent):
          return type == Shape2DType.Compound;
        default:
          return false;
      }
    }

    /// <summary>Whether the 3D field <paramref name="field"/> is shown for <paramref name="type"/>.</summary>
    public static bool IsShown(string field, Shape3DType type) {
      switch (field) {
        case nameof(Shape3DConfig.ShapeType):
          return true;
        case nameof(Shape3DConfig.PositionOffset):
          return type is Shape3DType.Sphere or Shape3DType.Box or Shape3DType.Capsule;
        case nameof(Shape3DConfig.UserTag):
          return type is not (Shape3DType.None or Shape3DType.Compound);
        case nameof(Shape3DConfig.RotationOffset):
          return type is Shape3DType.Box or Shape3DType.Capsule;
        case nameof(Shape3DConfig.SphereRadius):
          return type == Shape3DType.Sphere;
        case nameof(Shape3DConfig.BoxExtents):
          return type == Shape3DType.Box;
        case nameof(Shape3DConfig.CapsuleRadius):
        case nameof(Shape3DConfig.CapsuleHeight):
          return type == Shape3DType.Capsule;
        case nameof(Shape3DConfig.CompoundShapes):
        case nameof(Shape3DConfig.IsPersistent):
          return type == Shape3DType.Compound;
        default:
          return false;
      }
    }

    /// <summary>Whether a dynamic entity's 2D shape, or a compound entry when <paramref name="entry"/>, can be <paramref name="type"/>.</summary>
    public static bool IsAllowed(Shape2DType type, bool entry) {
      return !(entry && type == Shape2DType.Compound);
    }

    /// <summary>
    /// Whether a dynamic entity's 3D shape, or a compound entry when <paramref name="entry"/>, can be
    /// <paramref name="type"/>: never a mesh or a terrain, which are statics only.
    /// </summary>
    public static bool IsAllowed(Shape3DType type, bool entry) {
      return type is not (Shape3DType.Mesh or Shape3DType.Terrain) && !(entry && type == Shape3DType.Compound);
    }
  }
}
