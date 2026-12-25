#if TOOLS
namespace Quantum.Editor {
  using System.Collections.Generic;
  using System.Globalization;
  using Godot;
  using Photon.Deterministic;

  /// <summary>
  /// Bakes a level's static colliders from Godot's physics nodes (AB "Baking statics", DEC-054, R006 F2): each enabled
  /// shape of a <c>StaticBody2D/3D</c> becomes a solid static, each of an <c>Area2D/3D</c> a static trigger; rigid,
  /// character and animatable bodies are not statics, nor is any body on or under an entity node (a node with a
  /// <see cref="QuantumEntityPrototype"/> child). The Quantum layer is the single bit set in the body's
  /// <c>collision_layer</c>. 3D maps one to one, 2D flips y and divides by the pixels per unit the bake records
  /// (DEC-055, DEC-099). Node scale is applied per axis, as Unity applies <c>lossyScale</c>. Statics are collected in
  /// tree order and each one's collider index is its array index. A body's <see cref="QuantumStaticCollider"/> marker
  /// gives all its statics their mutable mode, physics material and user asset; a body without one keeps Quantum's
  /// defaults, and with the map's <see cref="QuantumStaticBakeMode.MarkedOnly"/> does not bake (DEC-148). A body's
  /// statics are one range of indices; a toggleable marker's range is linked to the marker for the runtime
  /// (<see cref="QuantumStaticLink"/>). A <c>ConcavePolygonShape3D</c> becomes a mesh static, each triangle reversed
  /// (R006 E4). Editor main thread.
  /// <para>
  /// The scene is read as instantiated from its file, outside the tree: global transforms are composed from the local
  /// ones as Godot composes them (<see cref="SceneTransforms"/>), so a level's scripts never run during a bake.
  /// </para>
  /// </summary>
  internal static class StaticsBaker {
    /// <summary>
    /// Bakes the statics of the scene <paramref name="sceneRoot"/> (read from <paramref name="scenePath"/>) into
    /// <paramref name="map"/>: <c>StaticColliders2D</c>, <c>StaticColliders3D</c> and the mesh triangles in
    /// <c>CollidersManagedTriangles</c>, keyed by their collider index. <paramref name="mode"/> picks the bodies that bake.
    /// Adds a link to <paramref name="links"/> for each toggleable marker whose body baked statics (DEC-148): its path
    /// relative to <paramref name="mapNode"/>, the level's <see cref="QuantumMap"/>, and its statics' collider indices.
    /// Adds one error per problem to <paramref name="errors"/>, each naming the scene and the node, the faults of the
    /// scene's markers first (<see cref="QuantumStaticCollider.Faults"/>); with errors the map is not to be used.
    /// </summary>
    public static void Bake(string scenePath, Node sceneRoot, Node mapNode, QuantumStaticBakeMode mode, FP pixelsPerUnit, Map map,
      List<QuantumStaticLink> links, List<string> errors) {
      CheckMarkers(scenePath, sceneRoot, errors);
      var statics2D = new List<MapStaticCollider2D>();
      var statics3D = new List<MapStaticCollider3D>();
      var meshes = new SortedDictionary<int, MeshTriangleVerticesCcw>();
      var pending = new Stack<Node>();
      pending.Push(sceneRoot);
      while (pending.Count > 0) {
        var node = pending.Pop();
        if (QuantumEntityPrototype.IsEntityNode(node)) {
          // Bodies on or under an entity node move with the entity: they are its colliders, not statics.
          continue;
        }
        // An AnimatableBody derives from StaticBody, but code moves it: it is no static body.
        if (QuantumStaticCollider.IsStaticBody(node)) {
          var marker = QuantumStaticCollider.Of(node);
          if (marker != null || mode == QuantumStaticBakeMode.All) {
            var first = node is CollisionObject3D ? statics3D.Count : statics2D.Count;
            switch (node) {
              case CollisionObject3D body:
                Bake3D(scenePath, sceneRoot, body, marker, statics3D, meshes, errors);
                break;
              case CollisionObject2D body:
                Bake2D(scenePath, sceneRoot, body, marker, pixelsPerUnit, statics2D, errors);
                break;
            }
            var count = (node is CollisionObject3D ? statics3D.Count : statics2D.Count) - first;
            if (count > 0 && marker != null && marker.MutableMode != PhysicsCommon.StaticColliderMutableMode.Immutable) {
              links.Add(new QuantumStaticLink(PathOf(mapNode, marker), first, count));
            }
          }
        }
        for (var i = node.GetChildCount() - 1; i >= 0; --i) {
          pending.Push(node.GetChild(i));
        }
      }
      map.StaticColliders2D = statics2D.ToArray();
      map.StaticColliders3D = statics3D.ToArray();
      map.CollidersManagedTriangles = meshes;
    }

    /// <summary>
    /// Adds an error for each fault of each <see cref="QuantumStaticCollider"/> in the scene, in tree order: every node is
    /// visited, those of instanced scenes and of entity nodes included, so a marker the walk skips is reported too.
    /// </summary>
    static void CheckMarkers(string scenePath, Node sceneRoot, List<string> errors) {
      var pending = new Stack<Node>();
      pending.Push(sceneRoot);
      while (pending.Count > 0) {
        var node = pending.Pop();
        if (node is QuantumStaticCollider marker) {
          foreach (var fault in marker.Faults()) {
            errors.Add($"{scenePath}: the QuantumStaticCollider '{PathOf(sceneRoot, marker)}': {fault} The scene is not baked.");
          }
        }
        for (var i = node.GetChildCount() - 1; i >= 0; --i) {
          pending.Push(node.GetChild(i));
        }
      }
    }

    static void Bake3D(string scenePath, Node sceneRoot, CollisionObject3D body, QuantumStaticCollider marker, List<MapStaticCollider3D> statics,
      SortedDictionary<int, MeshTriangleVerticesCcw> meshes, List<string> errors) {
      if (!TryGetLayer(scenePath, sceneRoot, body, body.CollisionLayer, errors, out var layer)) {
        return;
      }
      var settings = new StaticBodySettings(body.Name.ToString(), layer, body is Area3D, marker);
      foreach (var child in body.GetChildren()) {
        if (child is CollisionPolygon3D { Disabled: false } polygon) {
          errors.Add($"{scenePath}: the CollisionPolygon3D '{PathOf(sceneRoot, polygon)}' has no Quantum static equivalent. The scene is not baked.");
          continue;
        }
        if (child is not CollisionShape3D { Disabled: false } shapeNode) {
          continue;
        }
        var shape = shapeNode.Shape;
        if (shape == null) {
          continue;
        }
        try {
          BakeShape3D(scenePath, sceneRoot, shapeNode, shape, settings, statics, meshes, errors);
        } finally {
          // The scene was loaded past the cache with its dependencies: every shape is the bake's own.
          shape.Dispose();
        }
      }
    }

    static void BakeShape3D(string scenePath, Node sceneRoot, CollisionShape3D shapeNode, Shape3D shape, StaticBodySettings settings,
      List<MapStaticCollider3D> statics, SortedDictionary<int, MeshTriangleVerticesCcw> meshes, List<string> errors) {
      var t = SceneTransforms.GlobalTransform(shapeNode);
      var scale = t.Basis.Scale.Abs();
      var collider = new MapStaticCollider3D {
        Position = GodotSpace.ToQuantum(t.Origin),
        Rotation = GodotSpace.ToQuantum(t.Basis.GetRotationQuaternion()),
        PhysicsMaterial = settings.PhysicsMaterial,
        StaticData = settings.Data(statics.Count),
      };
      switch (shape) {
        case BoxShape3D box:
          collider.ShapeType = Shape3DType.Box;
          collider.BoxExtents = GodotSpace.ToQuantum(box.Size * scale * 0.5f);
          break;
        case SphereShape3D sphere:
          collider.ShapeType = Shape3DType.Sphere;
          collider.SphereRadius = FP.FromFloat_UNSAFE(sphere.Radius * Mathf.Max(scale.X, Mathf.Max(scale.Y, scale.Z)));
          break;
        case CapsuleShape3D capsule:
          // Both along the local y axis, the height including the caps (Unity's capsule with direction Y).
          collider.ShapeType = Shape3DType.Capsule;
          collider.CapsuleRadius = FP.FromFloat_UNSAFE(capsule.Radius * Mathf.Max(scale.X, scale.Z));
          collider.CapsuleHeight = FP.FromFloat_UNSAFE(capsule.Height * scale.Y);
          break;
        case ConcavePolygonShape3D concave:
          var triangles = Triangles(concave.Data, t, PathOf(sceneRoot, shapeNode));
          if (triangles == null) {
            return; // no faces: Godot collides with nothing either
          }
          triangles.MeshColliderIndex = statics.Count;
          meshes.Add(statics.Count, triangles);
          collider.ShapeType = Shape3DType.Mesh;
          break;
        default:
          errors.Add(UnsupportedShape(scenePath, sceneRoot, shapeNode, shape));
          return;
      }
      statics.Add(collider);
    }

    /// <summary>
    /// The world-space triangles of a trimesh's faces (three vertices per face, local to the shape), with equal
    /// vertices welded and each triangle reversed: <c>MeshTriangleVerticesCcw.Create</c> expects Unity's winding, and
    /// Godot's front faces wind the other way (R006 E4). A face with two equal corners has no area and is left out (the
    /// poles of Godot's <c>SphereMesh</c> have them; Quantum would log each). Null when no face is left.
    /// </summary>
    static MeshTriangleVerticesCcw Triangles(Vector3[] faces, Godot.Transform3D transform, string context) {
      var welded = new Dictionary<Vector3, int>();
      var vertices = new List<FPVector3>();
      int Weld(Vector3 vertex) {
        if (!welded.TryGetValue(vertex, out var index)) {
          index = vertices.Count;
          welded.Add(vertex, index);
          vertices.Add(GodotSpace.ToQuantum(vertex));
        }
        return index;
      }
      var indices = new List<int>(faces.Length);
      for (var i = 0; i + 2 < faces.Length; i += 3) {
        var a = Weld(faces[i]);
        var b = Weld(faces[i + 1]);
        var c = Weld(faces[i + 2]);
        if (a != b && b != c && c != a) {
          indices.Add(a);
          indices.Add(c);
          indices.Add(b);
        }
      }
      if (indices.Count == 0) {
        return null;
      }
      var triangles = MeshTriangleVerticesCcw.Create(vertices, indices, GodotSpace.ToQuantum(transform), context);
      return triangles.Triangles.Length > 0 ? triangles : null;
    }

    static void Bake2D(string scenePath, Node sceneRoot, CollisionObject2D body, QuantumStaticCollider marker, FP pixelsPerUnit,
      List<MapStaticCollider2D> statics, List<string> errors) {
      if (!TryGetLayer(scenePath, sceneRoot, body, body.CollisionLayer, errors, out var layer)) {
        return;
      }
      var settings = new StaticBodySettings(body.Name.ToString(), layer, body is Area2D, marker);
      foreach (var child in body.GetChildren()) {
        switch (child) {
          case CollisionShape2D { Disabled: false } shapeNode: {
            var shape = shapeNode.Shape;
            if (shape == null) {
              break;
            }
            try {
              if (shapeNode.OneWayCollision) {
                errors.Add(OneWay(scenePath, sceneRoot, shapeNode));
                break;
              }
              BakeShape2D(scenePath, sceneRoot, shapeNode, shape, settings, pixelsPerUnit, statics, errors);
            } finally {
              shape.Dispose();
            }
            break;
          }
          case CollisionPolygon2D { Disabled: false } polygon:
            if (polygon.OneWayCollision) {
              errors.Add(OneWay(scenePath, sceneRoot, polygon));
              break;
            }
            BakePolygon2D(polygon, settings, pixelsPerUnit, statics);
            break;
        }
      }
    }

    static void BakeShape2D(string scenePath, Node sceneRoot, CollisionShape2D shapeNode, Shape2D shape, StaticBodySettings settings,
      FP pixelsPerUnit, List<MapStaticCollider2D> statics, List<string> errors) {
      var t = SceneTransforms.GlobalTransform(shapeNode);
      var scale = t.Scale.Abs();
      var collider = new MapStaticCollider2D {
        Position = GodotSpace.ToQuantum2D(t.Origin, pixelsPerUnit),
        Rotation = GodotSpace.ToQuantumAngle2D(t.Rotation),
        Layer = settings.Layer,
        PhysicsMaterial = settings.PhysicsMaterial,
        StaticData = settings.Data(statics.Count),
      };
      switch (shape) {
        case RectangleShape2D rectangle:
          collider.ShapeType = Shape2DType.Box;
          collider.BoxExtents = new FPVector2(GodotSpace.ToQuantumLength2D(rectangle.Size.X * scale.X * 0.5f, pixelsPerUnit),
            GodotSpace.ToQuantumLength2D(rectangle.Size.Y * scale.Y * 0.5f, pixelsPerUnit));
          break;
        case CircleShape2D circle:
          collider.ShapeType = Shape2DType.Circle;
          collider.CircleRadius = GodotSpace.ToQuantumLength2D(circle.Radius * Mathf.Max(scale.X, scale.Y), pixelsPerUnit);
          break;
        case CapsuleShape2D capsule:
          // Both vertical, the height including the caps; Quantum's size is (diameter, height).
          collider.ShapeType = Shape2DType.Capsule;
          collider.CapsuleSize = new FPVector2(GodotSpace.ToQuantumLength2D(capsule.Radius * 2 * scale.X, pixelsPerUnit),
            GodotSpace.ToQuantumLength2D(capsule.Height * scale.Y, pixelsPerUnit));
          break;
        case ConvexPolygonShape2D convex:
          var points = convex.Points;
          if (points.Length < 3) {
            errors.Add($"{scenePath}: the CollisionShape2D '{PathOf(sceneRoot, shapeNode)}' has a ConvexPolygonShape2D with {points.Length.ToString(CultureInfo.InvariantCulture)} points; a polygon has at least 3. The scene is not baked.");
            return;
          }
          statics.Add(Polygon(points, t, settings, pixelsPerUnit, statics.Count));
          return;
        case SegmentShape2D segment:
          statics.Add(Edge(t * segment.A, t * segment.B, settings, pixelsPerUnit, statics.Count));
          return;
        case ConcavePolygonShape2D concave:
          var segments = concave.Segments;
          for (var i = 0; i + 1 < segments.Length; i += 2) {
            statics.Add(Edge(t * segments[i], t * segments[i + 1], settings, pixelsPerUnit, statics.Count));
          }
          return;
        default:
          errors.Add(UnsupportedShape(scenePath, sceneRoot, shapeNode, shape));
          return;
      }
      statics.Add(collider);
    }

    /// <summary>
    /// A <c>CollisionPolygon2D</c> as Godot builds its shapes: in <c>Solids</c> mode (3 points or more) one polygon per
    /// part of <c>Geometry2D.DecomposePolygonInConvex</c>, in <c>Segments</c> mode (2 points or more) one edge per side of
    /// the closed outline.
    /// </summary>
    static void BakePolygon2D(CollisionPolygon2D polygon, StaticBodySettings settings, FP pixelsPerUnit, List<MapStaticCollider2D> statics) {
      var t = SceneTransforms.GlobalTransform(polygon);
      var points = polygon.Polygon;
      if (polygon.BuildMode == CollisionPolygon2D.BuildModeEnum.Solids) {
        if (points.Length < 3) {
          return;
        }
        foreach (var part in Geometry2D.DecomposePolygonInConvex(points)) {
          statics.Add(Polygon(part, t, settings, pixelsPerUnit, statics.Count));
        }
      } else if (points.Length >= 2) {
        for (var i = 0; i < points.Length; ++i) {
          statics.Add(Edge(t * points[i], t * points[(i + 1) % points.Length], settings, pixelsPerUnit, statics.Count));
        }
      }
    }

    /// <summary>
    /// A convex polygon static from local points and their global transform, as Unity's polygon collider bakes it: the
    /// world vertices counter-clockwise, recentred on their centroid, which is the position.
    /// </summary>
    static MapStaticCollider2D Polygon(Vector2[] points, Godot.Transform2D transform, StaticBodySettings settings, FP pixelsPerUnit, int index) {
      var world = new FPVector2[points.Length];
      for (var i = 0; i < points.Length; ++i) {
        world[i] = GodotSpace.ToQuantum2D(transform * points[i], pixelsPerUnit);
      }
      if (FPVector2.IsClockWise(world)) {
        FPVector2.MakeCounterClockWise(world);
      }
      var local = FPVector2.RecenterPolygon(world);
      return new MapStaticCollider2D {
        Position = FPVector2.CalculatePolygonCentroid(world),
        Layer = settings.Layer,
        PhysicsMaterial = settings.PhysicsMaterial,
        ShapeType = Shape2DType.Polygon,
        PolygonCollider = new MapStaticCollider2DPolygonData { Vertices = local, Normals = FPVector2.CalculatePolygonNormals(local) },
        StaticData = settings.Data(index),
      };
    }

    /// <summary>An edge static between two global points in pixels: along its local x axis, half its length either side.</summary>
    static MapStaticCollider2D Edge(Vector2 from, Vector2 to, StaticBodySettings settings, FP pixelsPerUnit, int index) {
      var a = GodotSpace.ToQuantum2D(from, pixelsPerUnit);
      var b = GodotSpace.ToQuantum2D(to, pixelsPerUnit);
      var direction = b - a;
      return new MapStaticCollider2D {
        Position = (a + b) / 2,
        Rotation = FPMath.Atan2(direction.Y, direction.X),
        Layer = settings.Layer,
        PhysicsMaterial = settings.PhysicsMaterial,
        ShapeType = Shape2DType.Edge,
        EdgeExtent = direction.Magnitude / 2,
        StaticData = settings.Data(index),
      };
    }

    /// <summary>The Quantum layer of a body: the index of the one bit set in <paramref name="collisionLayer"/>; none or several is an error.</summary>
    static bool TryGetLayer(string scenePath, Node sceneRoot, Node body, uint collisionLayer, List<string> errors, out int layer) {
      var bits = System.Numerics.BitOperations.PopCount(collisionLayer);
      if (bits != 1) {
        errors.Add($"{scenePath}: the {body.GetClass()} '{PathOf(sceneRoot, body)}' has collision_layer {collisionLayer.ToString(CultureInfo.InvariantCulture)} "
          + $"({bits.ToString(CultureInfo.InvariantCulture)} bits set); a Quantum static has one layer, so set exactly one bit. The scene is not baked.");
        layer = 0;
        return false;
      }
      layer = System.Numerics.BitOperations.TrailingZeroCount(collisionLayer);
      return true;
    }

    static string UnsupportedShape(string scenePath, Node sceneRoot, Node shapeNode, Resource shape) {
      return $"{scenePath}: the {shapeNode.GetClass()} '{PathOf(sceneRoot, shapeNode)}' has a {shape.GetClass()}, which no Quantum static matches. The scene is not baked.";
    }

    static string OneWay(string scenePath, Node sceneRoot, Node shapeNode) {
      return $"{scenePath}: the {shapeNode.GetClass()} '{PathOf(sceneRoot, shapeNode)}' has one-way collision, which Quantum statics do not have. The scene is not baked.";
    }

    static string PathOf(Node sceneRoot, Node node) {
      using var path = sceneRoot.GetPathTo(node);
      return path.ToString();
    }
  }
}
#endif
