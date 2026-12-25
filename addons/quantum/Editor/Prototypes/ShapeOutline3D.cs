#if TOOLS
namespace Quantum.Editor {
  using System.Collections.Generic;
  using Godot;

  /// <summary>
  /// Wireframes of 3D shape configs as line segments (point pairs) in the entity frame (Godot axes, which are
  /// Quantum's): a sphere as three circles, a box as its twelve edges, a capsule as its two end circles, four side lines
  /// and the arcs of its caps, a compound as its entries. Offsets and rotations as Quantum builds the shape
  /// (<see cref="PhysicsHandles3D.Rotation(Shape3DConfig)"/>). Other types draw nothing. Pure functions.
  /// </summary>
  internal static class ShapeOutline3D {
    const int Segments = 32;

    /// <summary>Appends the segments of <paramref name="shape"/> (scaled, as baked) to <paramref name="lines"/>.</summary>
    public static void Append(Shape3DConfig shape, List<Vector3> lines) {
      if (shape == null) {
        return;
      }
      if (shape.ShapeType == Shape3DType.Compound) {
        if (shape.CompoundShapes != null) {
          foreach (var entry in shape.CompoundShapes) {
            Append(entry, lines);
          }
        }
        return;
      }
      Append(new Shape3DConfig.CompoundShapeData3D(shape), lines);
    }

    static void Append(Shape3DConfig.CompoundShapeData3D shape, List<Vector3> lines) {
      var transform = new Godot.Transform3D(new Basis(PhysicsHandles3D.Rotation(shape)), GodotSpace.ToGodot(shape.PositionOffset));
      var start = lines.Count;
      switch (shape.ShapeType) {
        case Shape3DType.Sphere: {
          var radius = shape.SphereRadius.AsFloat;
          Circle(lines, Vector3.Zero, Vector3.Right, Vector3.Up, radius, 0, Mathf.Tau);
          Circle(lines, Vector3.Zero, Vector3.Up, Vector3.Back, radius, 0, Mathf.Tau);
          Circle(lines, Vector3.Zero, Vector3.Back, Vector3.Right, radius, 0, Mathf.Tau);
          break;
        }
        case Shape3DType.Box: {
          var e = GodotSpace.ToGodot(shape.BoxExtents);
          for (var axis = 0; axis < 3; ++axis) {
            for (var corner = 0; corner < 4; ++corner) {
              // The four edges along one axis, at the corners of the other two.
              var a = new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, 0);
              var from = Swizzle(new Vector3(a.X, a.Y, -1), axis) * e;
              var to = Swizzle(new Vector3(a.X, a.Y, 1), axis) * e;
              lines.Add(from);
              lines.Add(to);
            }
          }
          break;
        }
        case Shape3DType.Capsule: {
          var radius = shape.CapsuleRadius.AsFloat;
          var extent = Mathf.Max(shape.CapsuleHeight.AsFloat / 2 - radius, 0);
          var top = new Vector3(0, extent, 0);
          Circle(lines, top, Vector3.Right, Vector3.Back, radius, 0, Mathf.Tau);
          Circle(lines, -top, Vector3.Right, Vector3.Back, radius, 0, Mathf.Tau);
          foreach (var side in new[] { Vector3.Right, Vector3.Left, Vector3.Back, Vector3.Forward }) {
            lines.Add(top + side * radius);
            lines.Add(-top + side * radius);
          }
          foreach (var side in new[] { Vector3.Right, Vector3.Back }) {
            Circle(lines, top, side, Vector3.Up, radius, 0, Mathf.Pi);
            Circle(lines, -top, side, Vector3.Down, radius, 0, Mathf.Pi);
          }
          break;
        }
      }
      for (var i = start; i < lines.Count; ++i) {
        lines[i] = transform * lines[i];
      }
    }

    /// <summary>Appends an arc around <paramref name="center"/> from angle <paramref name="from"/> to <paramref name="to"/>, in the plane of <paramref name="u"/> (angle 0) and <paramref name="v"/>.</summary>
    public static void Circle(List<Vector3> lines, Vector3 center, Vector3 u, Vector3 v, float radius, float from, float to) {
      var steps = Mathf.Max(2, Mathf.CeilToInt(Segments * (to - from) / Mathf.Tau));
      var previous = center + (u * Mathf.Cos(from) + v * Mathf.Sin(from)) * radius;
      for (var i = 1; i <= steps; ++i) {
        var angle = from + (to - from) * i / steps;
        var next = center + (u * Mathf.Cos(angle) + v * Mathf.Sin(angle)) * radius;
        lines.Add(previous);
        lines.Add(next);
        previous = next;
      }
    }

    /// <summary>Moves the z component of <paramref name="v"/> to axis <paramref name="axis"/> (0 x, 1 y, 2 z), the others after it in turn.</summary>
    static Vector3 Swizzle(Vector3 v, int axis) {
      return axis switch {
        0 => new Vector3(v.Z, v.X, v.Y),
        1 => new Vector3(v.Y, v.Z, v.X),
        _ => v,
      };
    }
  }
}
#endif
