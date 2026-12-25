#if TOOLS
namespace Quantum.Editor {
  using System.Collections.Generic;
  using Godot;
  using Photon.Deterministic;
  using Quantum.Prototypes;

  /// <summary>
  /// The items of "Create New → Quantum Scene", in menu order: Unity's entity items of "GameObject → Quantum"
  /// (<c>QuantumEditorObjectFactory</c>, its default XZ variants), each an entity prototype scene with the components
  /// and visual Unity's item sets up. Unity's transform mode is the root's type: a <see cref="Node"/> has none, a
  /// <see cref="Node3D"/> gives a <c>Transform3D</c>, a <see cref="Node2D"/> a <c>Transform2D</c>. Unity's primitive
  /// meshes are Godot's primitive meshes at their default sizes, which are Unity's; its flat 2D quad and circle meshes
  /// are <see cref="Polygon2D"/>s of the same size in pixels (the project setting
  /// <see cref="GodotSpace.PixelsPerUnitSetting"/>, read when the scene is made). Unity's static collider items and
  /// "Convert Colliders" make no entity scene and have no item here.
  /// Editor main thread.
  /// </summary>
  internal static class QuantumSceneTemplates {
    /// <summary>The submenu of the 2D items.</summary>
    internal const string Submenu2D = "2D";

    /// <summary>The submenu of the 3D items.</summary>
    internal const string Submenu3D = "3D";

    /// <summary>The points of the circle polygon, as many as the editor's outline of a circle collider has.</summary>
    const int CirclePoints = 32;

    /// <summary>Every item: Unity's 2D items, its 3D items, then "Node (No Transform) Entity".</summary>
    internal static IReadOnlyList<QuantumSceneTemplate> All { get; } = new[] {
      new QuantumSceneTemplate(Submenu2D, "Sprite Entity", "SpriteEntity2D",
        "A 2D entity with a Sprite2D to give a texture", SpriteEntity2D),
      new QuantumSceneTemplate(Submenu2D, "Quad Entity", "QuadEntity2D",
        "A 2D entity with a box collider of 1 × 1 units and a square polygon of its size", QuadEntity2D),
      new QuantumSceneTemplate(Submenu2D, "Circle Entity", "CircleEntity2D",
        "A 2D entity with a circle collider of radius 0.5 and a circle polygon of its size", CircleEntity2D),
      new QuantumSceneTemplate(Submenu2D, "Capsule Entity", "CapsuleEntity2D",
        "A 2D entity with a capsule collider of size 1 × 2, without visual", CapsuleEntity2D),
      new QuantumSceneTemplate(Submenu3D, "Box Entity", "BoxEntity",
        "A 3D entity with a box collider of 1 × 1 × 1 and a box mesh", BoxEntity),
      new QuantumSceneTemplate(Submenu3D, "Sphere Entity", "SphereEntity",
        "A 3D entity with a sphere collider of radius 0.5 and a sphere mesh", SphereEntity),
      new QuantumSceneTemplate(Submenu3D, "Capsule Entity", "CapsuleEntity",
        "A 3D entity with a capsule collider of radius 0.5 and height 2 and a capsule mesh", CapsuleEntity),
      new QuantumSceneTemplate(Submenu3D, "Character Controller Entity", "CharacterControllerEntity",
        "A 3D entity with a CharacterController3D, a sphere collider of radius 0.5 above its origin and a sphere mesh",
        CharacterControllerEntity),
      new QuantumSceneTemplate(Submenu3D, "Ragdoll Entity", QuantumRagdollTemplate.TemplateName,
        "A ragdoll scene: a humanoid skeleton with a skinned mesh, and a limb entity per main bone (Quantum → Build Ragdoll)",
        name => QuantumRagdollTemplate.Build(((SceneTree)Engine.GetMainLoop()).Root, name)),
      new QuantumSceneTemplate(null, "Node (No Transform) Entity", "NodeEntity",
        "An entity without transform or components: a Node with a prototype node and a view", NodeEntity),
    };

    /// <summary>
    /// Writes a new scene of <paramref name="template"/> to <c>&lt;folder&gt;/&lt;Name&gt;.tscn</c>, or
    /// <c>&lt;Name&gt;2.tscn</c>, <c>3</c>, ... when that file exists, with GUIDs on its views and its root prototype
    /// node as an editor save gives them, tells the editor's file system and bakes it, so systems can create it at once.
    /// Returns the path, or null after reporting a failed save.
    /// </summary>
    internal static string CreateScene(string folder, QuantumSceneTemplate template) {
      var prefix = folder.EndsWith('/') ? folder : folder + "/";
      var name = template.Name;
      for (var n = 2; FileAccess.FileExists(prefix + name + ".tscn"); ++n) {
        name = template.Name + n;
      }
      var path = prefix + name + ".tscn";
      var root = template.Build(name);
      QuantumSceneBaker.AssignViewGuids(root);
      QuantumSceneBaker.AssignPrototypeGuids(root);
      using var scene = new PackedScene();
      var error = scene.Pack(root);
      root.Free();
      if (error == Error.Ok) {
        error = ResourceSaver.Save(scene, path);
      }
      if (error != Error.Ok) {
        GD.PushError($"Quantum: cannot create {path}: {error}.");
        return null;
      }
      EditorInterface.Singleton.GetResourceFilesystem().UpdateFile(path);
      QuantumEditorPlugin.BakeProjectScenes(new[] { path }, all: false, reportSummary: false);
      return path;
    }

    /// <summary>Unity's "Empty Entity": a Node, so no transform (mode None), and no component; a transform is optional in Quantum.</summary>
    static Node NodeEntity(string name) {
      return Entity(new Node { Name = name }, new QuantumEntityPrototype(), null);
    }

    /// <summary>Unity's "2D → Sprite Entity": a 2D entity and a sprite without texture.</summary>
    static Node SpriteEntity2D(string name) {
      return Entity(new Node2D { Name = name }, new QuantumEntityPrototype(), new Sprite2D { Name = "Sprite" });
    }

    /// <summary>Unity's "2D → Quad Entity": a box collider of extents 0.5 and the quad it fills.</summary>
    static Node QuadEntity2D(string name) {
      var half = 0.5f * GodotSpace.ReadPixelsPerUnit();
      var square = new[] { new Vector2(-half, -half), new Vector2(half, -half), new Vector2(half, half), new Vector2(-half, half) };
      var shape = new Shape2DConfig { ShapeType = Shape2DType.Box, BoxExtents = FP._0_50 * FPVector2.One };
      return Entity(new Node2D { Name = name }, Collider2D(shape), new Polygon2D { Name = "Polygon", Polygon = square });
    }

    /// <summary>Unity's "2D → Circle Entity": a circle collider of radius 0.5 and the circle it fills.</summary>
    static Node CircleEntity2D(string name) {
      var radius = 0.5f * GodotSpace.ReadPixelsPerUnit();
      var circle = new Vector2[CirclePoints];
      for (var i = 0; i < CirclePoints; ++i) {
        circle[i] = Vector2.FromAngle(Mathf.Tau * i / CirclePoints) * radius;
      }
      var shape = new Shape2DConfig { ShapeType = Shape2DType.Circle, CircleRadius = FP._0_50 };
      return Entity(new Node2D { Name = name }, Collider2D(shape), new Polygon2D { Name = "Polygon", Polygon = circle });
    }

    /// <summary>Unity's "2D → Capsule Entity": a capsule collider of size 1 × 2; Unity removes the capsule's mesh.</summary>
    static Node CapsuleEntity2D(string name) {
      var shape = new Shape2DConfig { ShapeType = Shape2DType.Capsule, CapsuleSize = new FPVector2(1, 2) };
      return Entity(new Node2D { Name = name }, Collider2D(shape), null);
    }

    /// <summary>Unity's "3D → Box Entity": a box collider of extents 0.5 and Unity's cube, Godot's default box mesh.</summary>
    static Node BoxEntity(string name) {
      var shape = new Shape3DConfig { ShapeType = Shape3DType.Box, BoxExtents = FP._0_50 * FPVector3.One };
      return Entity(new Node3D { Name = name }, Collider3D(shape), new MeshInstance3D { Name = "Mesh", Mesh = new BoxMesh() });
    }

    /// <summary>Unity's "3D → Sphere Entity": a sphere collider of radius 0.5 and Unity's sphere, Godot's default sphere mesh.</summary>
    static Node SphereEntity(string name) {
      var shape = new Shape3DConfig { ShapeType = Shape3DType.Sphere, SphereRadius = FP._0_50 };
      return Entity(new Node3D { Name = name }, Collider3D(shape), new MeshInstance3D { Name = "Mesh", Mesh = new SphereMesh() });
    }

    /// <summary>Unity's "3D → Capsule Entity": a capsule collider of radius 0.5 and height 2 and Unity's capsule, Godot's default capsule mesh.</summary>
    static Node CapsuleEntity(string name) {
      var shape = new Shape3DConfig { ShapeType = Shape3DType.Capsule, CapsuleRadius = FP._0_50, CapsuleHeight = FP._2 };
      return Entity(new Node3D { Name = name }, Collider3D(shape), new MeshInstance3D { Name = "Mesh", Mesh = new CapsuleMesh() });
    }

    /// <summary>
    /// Unity's "3D → Character Controller Entity": a sphere collider of radius 0.5 half a unit above the origin, a
    /// <c>CharacterController3D</c> with no config (the default one) and the sphere mesh where the collider is.
    /// </summary>
    static Node CharacterControllerEntity(string name) {
      var shape = new Shape3DConfig { ShapeType = Shape3DType.Sphere, SphereRadius = FP._0_50, PositionOffset = new FPVector3(0, FP._0_50, 0) };
      var prototype = Collider3D(shape);
      var list = new QuantumComponentList();
      list.Set("Components/count", 1);
      list.Set("Components/0/__type", typeof(CharacterController3DPrototype).FullName);
      prototype.Components = list;
      var mesh = new MeshInstance3D { Name = "Mesh", Mesh = new SphereMesh(), Position = new Vector3(0, 0.5f, 0) };
      return Entity(new Node3D { Name = name }, prototype, mesh);
    }

    /// <summary>A prototype node with a <c>PhysicsCollider2D</c> of <paramref name="shape"/>, without null fields (DEC-090).</summary>
    static QuantumEntityPrototype Collider2D(Shape2DConfig shape) {
      AssetPropertyCodec.CreateMissingObjects(shape);
      var collider = new PhysicsCollider2DPrototype();
      AssetPropertyCodec.CreateMissingObjects(collider);
      collider.ShapeConfig = shape;
      return new QuantumEntityPrototype { PhysicsCollider2D = collider };
    }

    /// <summary>A prototype node with a <c>PhysicsCollider3D</c> of <paramref name="shape"/>, without null fields (DEC-090).</summary>
    static QuantumEntityPrototype Collider3D(Shape3DConfig shape) {
      AssetPropertyCodec.CreateMissingObjects(shape);
      var collider = new PhysicsCollider3DPrototype();
      AssetPropertyCodec.CreateMissingObjects(collider);
      collider.ShapeConfig = shape;
      return new QuantumEntityPrototype { PhysicsCollider3D = collider };
    }

    /// <summary>
    /// <paramref name="root"/> with <paramref name="prototype"/> as <c>Prototype</c>, a <c>View</c> that moves the root,
    /// and <paramref name="visual"/> when there is one, all owned by the root.
    /// </summary>
    static Node Entity(Node root, QuantumEntityPrototype prototype, Node visual) {
      prototype.Name = "Prototype";
      root.AddChild(prototype);
      root.AddChild(new QuantumEntityView { Name = "View" });
      if (visual != null) {
        root.AddChild(visual);
      }
      foreach (var child in root.GetChildren()) {
        child.Owner = root;
      }
      return root;
    }
  }
}
#endif
