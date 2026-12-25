#if TOOLS
namespace Quantum.Editor {
  using System.Collections.Generic;
  using Godot;

  /// <summary>
  /// Outlines of 2D shape configs as line segments (point pairs) in the entity frame in Quantum's 2D space (units, y
  /// up): a circle, a box, a capsule (vertical or horizontal by its direction), an edge, a compound as its entries.
  /// Offsets and rotations as Quantum builds the shape. A polygon draws a small cross at its center: its vertices are in
  /// its <c>PolygonCollider</c> asset, which the editor does not load to draw. Pure functions.
  /// </summary>
  internal static class ShapeOutline2D {
    const int Segments = 32;

    /// <summary>The half size of the cross that marks a polygon's center, in units.</summary>
    const float Mark = 0.1f;

    /// <summary>Appends the segments of <paramref name="shape"/> (scaled, as baked) to <paramref name="lines"/>.</summary>
    public static void Append(Shape2DConfig shape, List<Vector2> lines) {
      if (shape == null) {
        return;
      }
      if (shape.ShapeType == Shape2DType.Compound) {
        if (shape.CompoundShapes != null) {
          foreach (var entry in shape.CompoundShapes) {
            Append(entry, lines);
          }
        }
        return;
      }
      Append(new Shape2DConfig.CompoundShapeData2D(shape), lines);
    }

    static void Append(Shape2DConfig.CompoundShapeData2D shape, List<Vector2> lines) {
      var transform = new Transform2D(PhysicsHandles2D.Rotation(shape.ShapeType, shape.RotationOffset), PhysicsHandles2D.ToVector(shape.PositionOffset));
      var start = lines.Count;
      switch (shape.ShapeType) {
        case Shape2DType.Circle:
          Arc(lines, Vector2.Zero, shape.CircleRadius.AsFloat, 0, Mathf.Tau);
          break;
        case Shape2DType.Box: {
          var e = PhysicsHandles2D.ToVector(shape.BoxExtents);
          Polygon(lines, new Vector2(-e.X, -e.Y), new Vector2(e.X, -e.Y), new Vector2(e.X, e.Y), new Vector2(-e.X, e.Y));
          break;
        }
        case Shape2DType.Capsule: {
          var size = PhysicsHandles2D.ToVector(shape.CapsuleSize).Abs();
          var vertical = shape.CapsuleDirection == CapsuleDirection2D.Vertical;
          var radius = (vertical ? size.X : size.Y) / 2;
          var extent = Mathf.Max((vertical ? size.Y : size.X) / 2 - radius, 0);
          var axis = vertical ? new Vector2(0, 1) : Vector2.Right;
          var side = vertical ? Vector2.Right : new Vector2(0, 1);
          lines.Add(axis * extent + side * radius);
          lines.Add(-axis * extent + side * radius);
          lines.Add(axis * extent - side * radius);
          lines.Add(-axis * extent - side * radius);
          // Each cap is the half circle that faces away from the capsule's middle.
          var angle = axis.Angle();
          Arc(lines, axis * extent, radius, angle - Mathf.Pi / 2, angle + Mathf.Pi / 2);
          Arc(lines, -axis * extent, radius, angle + Mathf.Pi / 2, angle + Mathf.Pi * 3 / 2);
          break;
        }
        case Shape2DType.Edge: {
          var extent = shape.EdgeExtent.AsFloat;
          lines.Add(new Vector2(-extent, 0));
          lines.Add(new Vector2(extent, 0));
          break;
        }
        case Shape2DType.Polygon:
          lines.Add(new Vector2(-Mark, 0));
          lines.Add(new Vector2(Mark, 0));
          lines.Add(new Vector2(0, -Mark));
          lines.Add(new Vector2(0, Mark));
          break;
      }
      for (var i = start; i < lines.Count; ++i) {
        lines[i] = transform * lines[i];
      }
    }

    /// <summary>Appends an arc around <paramref name="center"/> from angle <paramref name="from"/> to <paramref name="to"/> (radians, counter-clockwise).</summary>
    public static void Arc(List<Vector2> lines, Vector2 center, float radius, float from, float to) {
      var steps = Mathf.Max(2, Mathf.CeilToInt(Segments * (to - from) / Mathf.Tau));
      var previous = center + Vector2.FromAngle(from) * radius;
      for (var i = 1; i <= steps; ++i) {
        var next = center + Vector2.FromAngle(from + (to - from) * i / steps) * radius;
        lines.Add(previous);
        lines.Add(next);
        previous = next;
      }
    }

    static void Polygon(List<Vector2> lines, params Vector2[] corners) {
      for (var i = 0; i < corners.Length; ++i) {
        lines.Add(corners[i]);
        lines.Add(corners[(i + 1) % corners.Length]);
      }
    }
  }
}
#endif
