#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using Godot;
  using Photon.Deterministic;
  using Quantum.Prototypes;

  /// <summary>
  /// The handles of a <see cref="QuantumEntityPrototype"/>'s 2D physics in the entity node's local space in Quantum's
  /// 2D axes (units, y up; the node's scale applies, as to Godot's own collision shapes): circle radius, box extents,
  /// capsule size, edge extent, the collider's position offset, and the body's center of mass, at the node's stored
  /// values. A drag to a point gives the values to store, as the node's property names and FP raw values. Axis handles
  /// follow the point's projection on the handle's axis, point handles the point. Pure functions;
  /// <see cref="EntityPrototypeCanvasEditor"/> calls them.
  /// </summary>
  internal static class PhysicsHandles2D {
    public const int CircleRadius = 0;
    public const int BoxExtentX = 1;
    public const int BoxExtentY = 2;
    public const int CapsuleSizeX = 3;
    public const int CapsuleSizeY = 4;
    public const int EdgeExtent = 5;
    public const int Offset = 6;
    public const int CenterOfMass = 7;

    const string Shape = nameof(QuantumEntityPrototype.PhysicsCollider2D) + "/" + nameof(PhysicsCollider2DPrototype.ShapeConfig) + "/";
    const string Mass = nameof(QuantumEntityPrototype.PhysicsBody2D) + "/" + nameof(PhysicsBody2DPrototype.CenterOfMass) + "/";

    /// <summary>The handle's name for the editor's undo history.</summary>
    public static string Name(int id) {
      return id switch {
        CircleRadius => "Circle Radius",
        BoxExtentX => "Box Extent X",
        BoxExtentY => "Box Extent Y",
        CapsuleSizeX => "Capsule Size X",
        CapsuleSizeY => "Capsule Size Y",
        EdgeExtent => "Edge Extent",
        Offset => "Position Offset",
        CenterOfMass => "Center Of Mass",
        _ => "",
      };
    }

    /// <summary>The properties of the node a drag of handle <paramref name="id"/> writes.</summary>
    public static string[] Properties(int id) {
      return id switch {
        CircleRadius => new[] { Shape + nameof(Shape2DConfig.CircleRadius) },
        BoxExtentX => new[] { Shape + nameof(Shape2DConfig.BoxExtents) + "/X" },
        BoxExtentY => new[] { Shape + nameof(Shape2DConfig.BoxExtents) + "/Y" },
        CapsuleSizeX => new[] { Shape + nameof(Shape2DConfig.CapsuleSize) + "/X" },
        CapsuleSizeY => new[] { Shape + nameof(Shape2DConfig.CapsuleSize) + "/Y" },
        EdgeExtent => new[] { Shape + nameof(Shape2DConfig.EdgeExtent) },
        Offset => new[] { Shape + "PositionOffset/X", Shape + "PositionOffset/Y" },
        CenterOfMass => new[] { Mass + "X", Mass + "Y" },
        _ => Array.Empty<string>(),
      };
    }

    /// <summary>
    /// The handles of <paramref name="node"/> in the entity node's local space: the collider's when it is enabled with
    /// a circle, box, capsule, edge or polygon (its offset only); the center of mass when the body bakes.
    /// </summary>
    public static List<(int Id, Vector2 Position)> Handles(QuantumEntityPrototype node) {
      var handles = new List<(int, Vector2)>();
      if (node.PhysicsCollider2D is not { ShapeConfig: { } shape } collider) {
        return handles;
      }
      var center = ToVector(shape.PositionOffset);
      var rotation = Rotation(shape.ShapeType, shape.RotationOffset);
      switch (shape.ShapeType) {
        case Shape2DType.Circle:
          handles.Add((CircleRadius, center + new Vector2(shape.CircleRadius.AsFloat, 0)));
          break;
        case Shape2DType.Box:
          handles.Add((BoxExtentX, center + new Vector2(shape.BoxExtents.X.AsFloat, 0).Rotated(rotation)));
          handles.Add((BoxExtentY, center + new Vector2(0, shape.BoxExtents.Y.AsFloat).Rotated(rotation)));
          break;
        case Shape2DType.Capsule:
          handles.Add((CapsuleSizeX, center + new Vector2(shape.CapsuleSize.X.AsFloat / 2, 0).Rotated(rotation)));
          handles.Add((CapsuleSizeY, center + new Vector2(0, shape.CapsuleSize.Y.AsFloat / 2).Rotated(rotation)));
          break;
        case Shape2DType.Edge:
          handles.Add((EdgeExtent, center + new Vector2(shape.EdgeExtent.AsFloat, 0).Rotated(rotation)));
          break;
      }
      if (shape.ShapeType is not (Shape2DType.None or Shape2DType.Compound)) {
        handles.Add((Offset, center));
      }
      if (!collider.IsTrigger && node.PhysicsBody2D is { } body) {
        handles.Add((CenterOfMass, ToVector(body.CenterOfMass)));
      }
      return handles;
    }

    /// <summary>
    /// The values a drag of handle <paramref name="id"/> to <paramref name="point"/> (in the entity node's local space)
    /// stores. Sizes do not go below zero.
    /// </summary>
    public static List<(string Name, long Raw)> Drag(QuantumEntityPrototype node, int id, Vector2 point) {
      var writes = new List<(string, long)>();
      if (node.PhysicsCollider2D is not { ShapeConfig: { } shape }) {
        return writes;
      }
      var center = ToVector(shape.PositionOffset);
      var rotation = Rotation(shape.ShapeType, shape.RotationOffset);
      var x = Vector2.Right.Rotated(rotation);
      var y = new Vector2(0, 1).Rotated(rotation);
      var names = Properties(id);
      switch (id) {
        case CircleRadius:
          Axis(writes, names[0], center, Vector2.Right, point, 1);
          break;
        case BoxExtentX:
        case EdgeExtent:
          Axis(writes, names[0], center, x, point, 1);
          break;
        case BoxExtentY:
          Axis(writes, names[0], center, y, point, 1);
          break;
        case CapsuleSizeX:
          Axis(writes, names[0], center, x, point, 2);
          break;
        case CapsuleSizeY:
          Axis(writes, names[0], center, y, point, 2);
          break;
        case Offset:
          writes.Add((names[0], FP.FromFloat_UNSAFE(point.X).RawValue));
          writes.Add((names[1], FP.FromFloat_UNSAFE(point.Y).RawValue));
          break;
        case CenterOfMass:
          if (node.PhysicsBody2D != null) {
            writes.Add((names[0], FP.FromFloat_UNSAFE(point.X).RawValue));
            writes.Add((names[1], FP.FromFloat_UNSAFE(point.Y).RawValue));
          }
          break;
      }
      return writes;
    }

    /// <summary>
    /// The counter-clockwise angle in radians of a shape in the entity's space: its rotation offset in degrees, as
    /// <c>Shape2DConfig.CompoundShapeData2D.CreateShape</c> turns it. A circle does not turn; a horizontal capsule's
    /// extra quarter turn is in its size, whose x and y stay the shape's x and y.
    /// </summary>
    public static float Rotation(Shape2DType type, FP rotationOffset) {
      return type == Shape2DType.Circle ? 0 : (rotationOffset * FP.Deg2Rad).AsFloat;
    }

    /// <summary>A Quantum 2D vector as a Godot vector, in the same space (units, y up).</summary>
    public static Vector2 ToVector(FPVector2 value) {
      return new Vector2(value.X.AsFloat, value.Y.AsFloat);
    }

    /// <summary>
    /// Writes the projection of <paramref name="point"/> on the axis from <paramref name="center"/>, at least zero,
    /// times <paramref name="factor"/> (2 for a size from its half).
    /// </summary>
    static void Axis(List<(string, long)> writes, string name, Vector2 center, Vector2 axis, Vector2 point, float factor) {
      var value = Mathf.Max((point - center).Dot(axis), 0) * factor;
      writes.Add((name, FP.FromFloat_UNSAFE(value).RawValue));
    }
  }
}
#endif
