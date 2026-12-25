#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using Godot;

  /// <summary>
  /// The "Ragdoll Entity" template (<see cref="QuantumSceneTemplates"/>), the counterpart of Unity's
  /// "Quantum → 3D → Ragdoll Entity": a ragdoll scene built in code. The root entity node has a prototype node and a
  /// view; <c>Skeleton</c> has every bone of Godot's <see cref="SkeletonProfileHumanoid"/> at its reference pose and a
  /// skinned <c>Mesh</c>; <see cref="QuantumRagdollBuilder"/> builds the limbs. The mesh is made of the limbs' collider
  /// shapes, each weighted fully to its limb's bone, so the model shows what collides and moves with the bones.
  /// Editor main thread.
  /// </summary>
  internal static class QuantumRagdollTemplate {
    /// <summary>The template's name: the root node's and the file's, numbered when the file exists.</summary>
    internal const string TemplateName = "RagdollEntity";

    // Low-poly primitives keep the template's file small.
    const int RadialSegments = 12;
    const int SphereRings = 6;
    const int CapsuleRings = 2;

    /// <summary>
    /// The template's node tree, its root named <paramref name="name"/> and owning every node below it, out of the tree
    /// and without GUIDs. The builder reads global transforms, so the root is a child of <paramref name="parent"/>, a
    /// node in the tree, while the limbs are built.
    /// </summary>
    internal static Node3D Build(Node parent, string name) {
      var root = new Node3D { Name = name };
      root.AddChild(new QuantumEntityPrototype { Name = "Prototype" });
      root.AddChild(new QuantumEntityView { Name = "View" });
      var skeleton = HumanoidSkeleton();
      root.AddChild(skeleton);
      var errors = new List<string>();
      parent.AddChild(root);
      Node3D limbs;
      try {
        limbs = QuantumRagdollBuilder.Build(root, skeleton, errors);
      } finally {
        parent.RemoveChild(root);
      }
      if (limbs == null) {
        // The profile has every bone the builder looks for.
        root.Free();
        throw new InvalidOperationException(string.Join(" ", errors));
      }
      root.AddChild(limbs);
      skeleton.AddChild(SkinnedMesh(skeleton, limbs));
      foreach (var child in root.GetChildren()) {
        SetOwner(child, root);
      }
      return root;
    }

    /// <summary>A skeleton named <c>Skeleton</c> with the bones of <see cref="SkeletonProfileHumanoid"/>, rest and pose its reference poses.</summary>
    static Skeleton3D HumanoidSkeleton() {
      using var profile = new SkeletonProfileHumanoid();
      var skeleton = new Skeleton3D { Name = "Skeleton" };
      for (var i = 0; i < profile.BoneSize; ++i) {
        skeleton.AddBone(profile.GetBoneName(i));
      }
      for (var i = 0; i < profile.BoneSize; ++i) {
        var parent = profile.GetBoneParent(i);
        if (!parent.IsEmpty) {
          skeleton.SetBoneParent(i, skeleton.FindBone(parent));
        }
        skeleton.SetBoneRest(i, profile.GetReferencePose(i));
      }
      skeleton.ResetBonePoses();
      return skeleton;
    }

    /// <summary>
    /// The skinned <c>Mesh</c> of <paramref name="skeleton"/>: a surface per limb of <paramref name="limbs"/>, its
    /// collider shape in the skeleton's rest space, every vertex weighted fully to the limb's bone.
    /// </summary>
    static MeshInstance3D SkinnedMesh(Skeleton3D skeleton, Node3D limbs) {
      var mesh = new ArrayMesh();
      // The container and the skeleton are children of the root.
      var toSkeleton = skeleton.Transform.AffineInverse() * limbs.Transform;
      foreach (var child in limbs.GetChildren()) {
        var limb = (Node3D)child;
        var shape = limb.GetNode<QuantumEntityPrototype>("Prototype").PhysicsCollider3D.ShapeConfig;
        var bone = skeleton.FindBone(limb.GetNode<QuantumRagdollLimbView>("View").Bone);
        using var primitive = Primitive(shape);
        var transform = toSkeleton * limb.Transform * new Godot.Transform3D(Basis.Identity, GodotSpace.ToGodot(shape.PositionOffset));
        var arrays = primitive.GetMeshArrays();
        var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
        var tangents = arrays[(int)Mesh.ArrayType.Tangent].AsFloat32Array();
        var bones = new int[vertices.Length * 4];
        var weights = new float[vertices.Length * 4];
        for (var i = 0; i < vertices.Length; ++i) {
          vertices[i] = transform * vertices[i];
          normals[i] = (transform.Basis * normals[i]).Normalized();
          var tangent = (transform.Basis * new Vector3(tangents[i * 4], tangents[i * 4 + 1], tangents[i * 4 + 2])).Normalized();
          (tangents[i * 4], tangents[i * 4 + 1], tangents[i * 4 + 2]) = (tangent.X, tangent.Y, tangent.Z);
          bones[i * 4] = bone;
          weights[i * 4] = 1;
        }
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Tangent] = tangents;
        arrays[(int)Mesh.ArrayType.Bones] = bones;
        arrays[(int)Mesh.ArrayType.Weights] = weights;
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
      }
      return new MeshInstance3D { Name = "Mesh", Mesh = mesh, Skeleton = "..", Skin = skeleton.CreateSkinFromRestTransforms() };
    }

    /// <summary>The primitive mesh of a limb's collider shape, at its center; the builder's capsules lie along +Y, as Godot's.</summary>
    static PrimitiveMesh Primitive(Shape3DConfig shape) {
      switch (shape.ShapeType) {
        case Shape3DType.Box:
          return new BoxMesh { Size = GodotSpace.ToGodot(shape.BoxExtents) * 2 };
        case Shape3DType.Sphere: {
          var radius = shape.SphereRadius.AsFloat;
          return new SphereMesh { Radius = radius, Height = radius * 2, RadialSegments = RadialSegments, Rings = SphereRings };
        }
        case Shape3DType.Capsule:
          return new CapsuleMesh { Radius = shape.CapsuleRadius.AsFloat, Height = shape.CapsuleHeight.AsFloat, RadialSegments = RadialSegments, Rings = CapsuleRings };
        default:
          throw new InvalidOperationException($"the ragdoll builder made a {shape.ShapeType} shape, which the template does not draw");
      }
    }

    static void SetOwner(Node node, Node owner) {
      node.Owner = owner;
      foreach (var child in node.GetChildren()) {
        SetOwner(child, owner);
      }
    }
  }
}
#endif
