#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using Godot;
  using Photon.Deterministic;
  using Quantum.Prototypes;

  /// <summary>
  /// The handles of a <see cref="QuantumEntityPrototype"/>'s 3D physics in the entity node's local space (Godot axes,
  /// which are Quantum's; the node's scale applies, as to Godot's own collision shapes): sphere radius, box extents,
  /// capsule radius and height, the collider's position offset, and the body's center of mass, at the node's stored
  /// values. A drag gives the values to store, as the node's property names and FP raw values. Axis handles follow the
  /// closest point of the pick ray on the handle's axis, point handles the pick ray on the plane through the handle that
  /// faces the view. Pure functions; <see cref="EntityPrototypeGizmoPlugin"/> calls them.
  /// </summary>
  internal static class PhysicsHandles3D {
    public const int SphereRadius = 0;
    public const int BoxExtentX = 1;
    public const int BoxExtentY = 2;
    public const int BoxExtentZ = 3;
    public const int CapsuleRadius = 4;
    public const int CapsuleHeight = 5;
    public const int Offset = 6;
    public const int CenterOfMass = 7;

    const string Shape = nameof(QuantumEntityPrototype.PhysicsCollider3D) + "/" + nameof(PhysicsCollider3DPrototype.ShapeConfig) + "/";
    const string Mass = nameof(QuantumEntityPrototype.PhysicsBody3D) + "/" + nameof(PhysicsBody3DPrototype.CenterOfMass) + "/";

    /// <summary>The handle's name for the editor's tooltip and undo history.</summary>
    public static string Name(int id) {
      return id switch {
        SphereRadius => "Sphere Radius",
        BoxExtentX => "Box Extent X",
        BoxExtentY => "Box Extent Y",
        BoxExtentZ => "Box Extent Z",
        CapsuleRadius => "Capsule Radius",
        CapsuleHeight => "Capsule Height",
        Offset => "Position Offset",
        CenterOfMass => "Center Of Mass",
        _ => "",
      };
    }

    /// <summary>The properties of the node a drag of handle <paramref name="id"/> writes.</summary>
    public static string[] Properties(int id) {
      return id switch {
        SphereRadius => new[] { Shape + nameof(Shape3DConfig.SphereRadius) },
        BoxExtentX => new[] { Shape + nameof(Shape3DConfig.BoxExtents) + "/X" },
        BoxExtentY => new[] { Shape + nameof(Shape3DConfig.BoxExtents) + "/Y" },
        BoxExtentZ => new[] { Shape + nameof(Shape3DConfig.BoxExtents) + "/Z" },
        CapsuleRadius => new[] { Shape + nameof(Shape3DConfig.CapsuleRadius) },
        CapsuleHeight => new[] { Shape + nameof(Shape3DConfig.CapsuleHeight) },
        Offset => new[] { Shape + "PositionOffset/X", Shape + "PositionOffset/Y", Shape + "PositionOffset/Z" },
        CenterOfMass => new[] { Mass + "X", Mass + "Y", Mass + "Z" },
        _ => Array.Empty<string>(),
      };
    }

    /// <summary>
    /// The handles of <paramref name="node"/> in the entity node's local space: the collider's when it is enabled with
    /// a sphere, box or capsule; the center of mass when the body bakes.
    /// </summary>
    public static List<(int Id, Vector3 Position)> Handles(QuantumEntityPrototype node) {
      var handles = new List<(int, Vector3)>();
      if (node.PhysicsCollider3D is not { ShapeConfig: { } shape } collider) {
        return handles;
      }
      var center = GodotSpace.ToGodot(shape.PositionOffset);
      var rotation = Rotation(shape);
      switch (shape.ShapeType) {
        case Shape3DType.Sphere:
          handles.Add((SphereRadius, center + new Vector3(shape.SphereRadius.AsFloat, 0, 0)));
          break;
        case Shape3DType.Box:
          var extents = GodotSpace.ToGodot(shape.BoxExtents);
          handles.Add((BoxExtentX, center + rotation * new Vector3(extents.X, 0, 0)));
          handles.Add((BoxExtentY, center + rotation * new Vector3(0, extents.Y, 0)));
          handles.Add((BoxExtentZ, center + rotation * new Vector3(0, 0, extents.Z)));
          break;
        case Shape3DType.Capsule:
          handles.Add((CapsuleRadius, center + rotation * new Vector3(shape.CapsuleRadius.AsFloat, 0, 0)));
          handles.Add((CapsuleHeight, center + rotation * new Vector3(0, shape.CapsuleHeight.AsFloat / 2, 0)));
          break;
      }
      if (shape.ShapeType is Shape3DType.Sphere or Shape3DType.Box or Shape3DType.Capsule) {
        handles.Add((Offset, center));
      }
      if (!collider.IsTrigger && node.PhysicsBody3D is { } body) {
        handles.Add((CenterOfMass, GodotSpace.ToGodot(body.CenterOfMass)));
      }
      return handles;
    }

    /// <summary>
    /// The values a drag of handle <paramref name="id"/> along the pick ray (<paramref name="origin"/>,
    /// <paramref name="direction"/>, in the entity node's local space) stores, or an empty list when the ray gives none
    /// (parallel to the handle's axis or plane). <paramref name="viewNormal"/> is the normal, in local space, of the plane
    /// that faces the view (the transposed basis times the view's forward axis). Sizes do not go below zero, and a
    /// capsule's height not below its diameter.
    /// </summary>
    public static List<(string Name, long Raw)> Drag(QuantumEntityPrototype node, int id, Vector3 origin, Vector3 direction, Vector3 viewNormal) {
      var writes = new List<(string, long)>();
      if (node.PhysicsCollider3D is not { ShapeConfig: { } shape }) {
        return writes;
      }
      var center = GodotSpace.ToGodot(shape.PositionOffset);
      var rotation = Rotation(shape);
      var names = Properties(id);
      switch (id) {
        case SphereRadius:
          Axis(writes, names[0], center, Vector3.Right, origin, direction, 0, 1);
          break;
        case BoxExtentX:
        case CapsuleRadius:
          Axis(writes, names[0], center, rotation * Vector3.Right, origin, direction, 0, 1);
          break;
        case BoxExtentY:
          Axis(writes, names[0], center, rotation * Vector3.Up, origin, direction, 0, 1);
          break;
        case BoxExtentZ:
          Axis(writes, names[0], center, rotation * Vector3.Back, origin, direction, 0, 1);
          break;
        case CapsuleHeight:
          Axis(writes, names[0], center, rotation * Vector3.Up, origin, direction, shape.CapsuleRadius.AsFloat, 2);
          break;
        case Offset:
          if (Point(center, origin, direction, viewNormal) is { } offset) {
            Write(writes, names, offset);
          }
          break;
        case CenterOfMass:
          if (node.PhysicsBody3D is { } body && Point(GodotSpace.ToGodot(body.CenterOfMass), origin, direction, viewNormal) is { } mass) {
            Write(writes, names, mass);
          }
          break;
      }
      return writes;
    }

    /// <summary>
    /// The rotation of a shape in the entity's space: its rotation offset in Euler degrees and, for a capsule, the turn
    /// from Quantum's y axis to its direction, as <c>Shape3DConfig.CompoundShapeData3D.CreateShape</c> builds it. A sphere
    /// does not turn.
    /// </summary>
    public static Quaternion Rotation(Shape3DConfig shape) {
      return Rotation(shape.ShapeType, shape.RotationOffset, shape.CapsuleDirection);
    }

    /// <summary><see cref="Rotation(Shape3DConfig)"/> of a compound entry.</summary>
    public static Quaternion Rotation(Shape3DConfig.CompoundShapeData3D shape) {
      return Rotation(shape.ShapeType, shape.RotationOffset, shape.CapsuleDirection);
    }

    static Quaternion Rotation(Shape3DType type, FPVector3 offset, CapsuleDirection3D direction) {
      if (type == Shape3DType.Sphere) {
        return Quaternion.Identity;
      }
      if (type == Shape3DType.Capsule) {
        if (direction == CapsuleDirection3D.X) {
          offset.Z += 90;
        } else if (direction == CapsuleDirection3D.Z) {
          offset.X += 90;
        }
      }
      return GodotSpace.ToGodot(FPQuaternion.Euler(offset)).Normalized();
    }

    /// <summary>
    /// Writes the distance from <paramref name="center"/> along <paramref name="axis"/> to the ray's closest point, at
    /// least <paramref name="minimum"/>, times <paramref name="factor"/> (2 for a height from its half).
    /// </summary>
    static void Axis(List<(string, long)> writes, string name, Vector3 center, Vector3 axis, Vector3 origin, Vector3 direction, float minimum,
      float factor) {
      // The closest points of the lines center + s * axis and origin + t * direction.
      var w = center - origin;
      var b = axis.Dot(direction);
      var c = direction.Dot(direction);
      var a = axis.Dot(axis);
      var denominator = a * c - b * b;
      if (denominator <= 1e-6f * a * c) {
        // Parallel within float precision: the ray picks no point of the axis.
        return;
      }
      var s = (b * direction.Dot(w) - c * axis.Dot(w)) / denominator;
      writes.Add((name, FP.FromFloat_UNSAFE(Mathf.Max(s, minimum) * factor).RawValue));
    }

    /// <summary>Where the ray meets the plane through <paramref name="point"/> with the normal <paramref name="normal"/>, or null.</summary>
    static Vector3? Point(Vector3 point, Vector3 origin, Vector3 direction, Vector3 normal) {
      var along = direction.Dot(normal);
      if (along * along <= 1e-6f * direction.LengthSquared() * normal.LengthSquared()) {
        return null;
      }
      return origin + direction * ((point - origin).Dot(normal) / along);
    }

    /// <summary>Writes a point's components.</summary>
    static void Write(List<(string, long)> writes, string[] names, Vector3 point) {
      var value = GodotSpace.ToQuantum(point);
      writes.Add((names[0], value.X.RawValue));
      writes.Add((names[1], value.Y.RawValue));
      writes.Add((names[2], value.Z.RawValue));
    }
  }
}
#endif
