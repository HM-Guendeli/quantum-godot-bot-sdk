#if TOOLS
namespace Quantum.Editor {
  using System.Collections.Generic;
  using Godot;
  using Photon.Deterministic;
  using Quantum.Physics3D;
  using Quantum.Prototypes;

  /// <summary>
  /// Builds the limbs of a ragdoll scene from a humanoid <see cref="Skeleton3D"/>, the port of
  /// <c>QuantumRagdoll.RagdollParameters.BuildRagDoll</c> of Quantum 3.1.1 (the body measured in the hips space, the
  /// chest box and the chest and head joints' chest-side anchors in the chest space, the hips required, drag on every
  /// limb), with the defaults of its <c>Reset</c> (three sizes in meters, below) and no
  /// parts filter, material or per-limb overrides. Bones are found by their <see cref="SkeletonProfileHumanoid"/> names. Every built bone gets a
  /// limb node named after it, at the bone's global rest pose (rotation and origin, as "Place Limbs at Bones" places it),
  /// with a <see cref="QuantumEntityPrototype"/> <c>Prototype</c> (collider, body and, except on the hips, a component
  /// list with one character joint to its parent limb) and a <see cref="QuantumRagdollLimbView"/> <c>View</c>. The limb
  /// nodes are siblings under one container, <see cref="LimbsName"/>, so a rebuild replaces one node.
  /// <para>
  /// Positions come from the bones' global rest poses; Unity's lossy scale of a limb is the limb node's global scale,
  /// the scene root's, which the bake applies to the shapes again. Unity's axes and limits are copied component by
  /// component, as Godot's 3D space maps one to one onto Quantum's (<see cref="GodotSpace"/>); a limb's capsule lies
  /// along the bone's +Y, toward its child, Unity's default bone direction. Editor main thread.
  /// </para>
  /// </summary>
  internal static class QuantumRagdollBuilder {
    /// <summary>The name of the container node of the limb nodes, a child of the scene root.</summary>
    internal const string LimbsName = "RagdollLimbs";

    /// <summary>The bone a ragdoll needs: the hips, the center of mass every other limb is measured from.</summary>
    internal const string HipsBone = "Hips";

    // The fractions of the total mass, Unity's constants.
    internal const float HipsMass = 0.35f;
    internal const float ChestMass = 0.15f;
    internal const float HeadMass = 0.08f;
    internal const float ArmMass = 0.025f;
    internal const float ElbowMass = 0.025f;
    internal const float LegMass = 0.10f;
    internal const float KneeMass = 0.06f;

    // Unity's Reset values; the ones it leaves at zero are clamped by its OnValidate. The limb thickness (0.18), joint
    // distance (0.05) and head size (0.4) are sized for a humanoid in meters instead: Unity's give a chest box of
    // negative width where the upper arms are less than 0.46 apart, as on Godot's humanoid profile (0.2).
    internal const float LimbThickness = 0.05f;
    internal const float ChestThickness = 0.001f;
    internal const float ChestForwardOffset = 0;
    internal const float BellyThickness = 0.001f;
    internal const float BellyForwardOffset = 0;
    internal const float JointDistance = 0.02f;
    internal const float HeadSize = 0.12f;
    internal const float HeadDistance = 0.1f;
    internal const float TotalMass = 20;
    internal const float Drag = 1;

    /// <summary>
    /// The limb container for <paramref name="skeleton"/>, below <paramref name="root"/> (the scene root, an ancestor of
    /// the skeleton; both in the tree): a new <see cref="Node3D"/> named <see cref="LimbsName"/>, at the root's origin,
    /// not in the tree. A skeleton without a <see cref="HipsBone"/> or outside the root adds a line to
    /// <paramref name="errors"/> and gives null.
    /// </summary>
    internal static Node3D Build(Node3D root, Skeleton3D skeleton, List<string> errors) {
      if (!root.IsAncestorOf(skeleton)) {
        errors.Add($"Build Ragdoll: the skeleton '{skeleton.Name}' is not below the scene root '{root.Name}'.");
        return null;
      }
      if (skeleton.FindBone(HipsBone) < 0) {
        errors.Add($"Build Ragdoll: the skeleton '{skeleton.Name}' has no '{HipsBone}' bone. The builder finds bones by Godot's humanoid names "
          + "(SkeletonProfileHumanoid): retarget the model to it on import.");
        return null;
      }
      var scale = root.GlobalTransform.Basis.Scale;
      var toRoot = root.GlobalTransform.AffineInverse();
      var limbs = new Node3D { Name = LimbsName };

      string Bone(params string[] names) {
        foreach (var name in names) {
          if (skeleton.FindBone(name) >= 0) {
            return name;
          }
        }
        return null;
      }

      // A bone's global rest pose: its rest transform in the world (with the skeleton's scale) and its rotation and origin.
      Godot.Transform3D Rest(string bone) => skeleton.GlobalTransform * skeleton.GetBoneGlobalRest(skeleton.FindBone(bone));
      Godot.Transform3D Pose(string bone) {
        var rest = Rest(bone);
        return new Godot.Transform3D(new Basis(rest.Basis.GetRotationQuaternion()), rest.Origin);
      }

      QuantumEntityPrototype AddLimb(string bone) {
        var rest = Rest(bone);
        var pose = Pose(bone);
        var global = new Godot.Transform3D(pose.Basis * Basis.FromScale(scale), pose.Origin);
        var node = new Node3D { Name = bone, Transform = toRoot * global };
        var prototype = new QuantumEntityPrototype { Name = "Prototype" };
        node.AddChild(prototype);
        node.AddChild(new QuantumRagdollLimbView { Name = "View", Skeleton = skeleton, Bone = bone, BoneOffset = global.AffineInverse() * rest });
        limbs.AddChild(node);
        return prototype;
      }

      // Unity's CreateLimb: a capsule along the bone's +Y from the joint toward the next bone, a joint distance short.
      QuantumEntityPrototype AddCapsuleLimb(string from, string to, float massPercent) {
        var prototype = AddLimb(from);
        var capsuleHeight = (Pose(from).Origin.DistanceTo(Pose(to).Origin) - JointDistance) / scale.Y;
        var shape = Shape(Shape3DType.Capsule, Vector3.Up * (capsuleHeight / 2 + JointDistance / scale.Y / 2));
        shape.CapsuleRadius = FP.FromFloat_UNSAFE(LimbThickness);
        shape.CapsuleHeight = FP.FromFloat_UNSAFE(capsuleHeight);
        shape.CapsuleDirection = CapsuleDirection3D.Y;
        SetPhysics(prototype, shape, massPercent);
        return prototype;
      }

      // Unity's CreateLimbAndConnectAt with computeRelative: the joint sits at the limb's origin.
      void AddConnectedLimb(string start, string end, string connectedAt, float massPercent, Vector3 twist, Vector3 swing, FP lowAngle, FP upperAngle,
        FP swing1, FP swing2) {
        if (start == null || end == null || connectedAt == null) {
          return;
        }
        var prototype = AddCapsuleLimb(start, end, massPercent);
        var connectedAnchor = Pose(connectedAt).Inverse() * Pose(start).Origin;
        Connect(prototype, connectedAt, Vector3.Zero, connectedAnchor, twist, swing, lowAngle, upperAngle, swing1, swing2);
      }

      var hips = HipsBone;
      var chest = Bone("Chest");
      var head = Bone("Head");
      var leftArm = Bone("LeftUpperArm");
      var leftElbow = Bone("LeftLowerArm");
      var leftHand = Bone("LeftIndexDistal", "LeftHand");
      var rightArm = Bone("RightUpperArm");
      var rightElbow = Bone("RightLowerArm");
      var rightHand = Bone("RightIndexDistal", "RightHand");
      var leftLeg = Bone("LeftUpperLeg");
      var leftKnee = Bone("LeftLowerLeg");
      var leftFoot = Bone("LeftToes", "LeftFoot");
      var rightLeg = Bone("RightUpperLeg");
      var rightKnee = Bone("RightLowerLeg");
      var rightFoot = Bone("RightToes", "RightFoot");

      // All positions are in the hips space; Unity's defaults stand in for missing bones.
      var toHips = Pose(hips).Inverse();
      Vector3 InHips(string bone, Vector3 fallback) => bone == null ? fallback : toHips * Pose(bone).Origin;
      var chestPosition = InHips(chest, new Vector3(0, 1.1f, 0));
      var rightArmPosition = InHips(rightArm, new Vector3(0.8f, 0.5f, 0));
      var leftArmPosition = InHips(leftArm, new Vector3(-0.8f, 0.5f, 0));
      var rightLegPosition = InHips(rightLeg, new Vector3(0.4f, -0.7f, 0));
      var leftLegPosition = InHips(leftLeg, new Vector3(-0.4f, -0.7f, 0));
      var midShoulders = (rightArmPosition + leftArmPosition) / 2;
      var midLegs = (rightLegPosition + leftLegPosition) / 2;
      var midBody = (midShoulders + midLegs) / 2;

      // With a chest, the spine runs from the legs through the chest to the shoulders and the middle of the body lies
      // half the spine up the legs-to-chest line; hipsToChest turns a hips-space vector into the chest space.
      var hipsToChest = Basis.Identity;
      var chestToShoulders = Vector3.Zero;
      var spineLength = 0f;
      if (chest != null) {
        hipsToChest = Pose(chest).Basis.Inverse() * Pose(hips).Basis;
        chestToShoulders = hipsToChest * (midShoulders - chestPosition);
        spineLength = midLegs.DistanceTo(chestPosition) + chestToShoulders.Length();
        midBody = midLegs + (chestPosition - midLegs).Normalized() * (spineLength / 2);
      }

      // The hips: a box from the legs up to the middle of the body.
      {
        var widthExtent = rightLegPosition.DistanceTo(leftLegPosition) / 2;
        var heightExtent = midBody.DistanceTo(midLegs) / 2 - JointDistance * scale.Y;
        var offset = (midBody + midLegs) / 2 / scale.Y + Vector3.ModelFront * BellyForwardOffset;
        var shape = Shape(Shape3DType.Box, offset);
        shape.BoxExtents = GodotSpace.ToQuantum(new Vector3(widthExtent, heightExtent, (LimbThickness + BellyThickness) * scale.Z) / scale);
        SetPhysics(AddLimb(hips), shape, HipsMass);
      }

      // The chest, in the chest space: a box from the shoulders half the spine toward the chest bone, joined to the hips
      // at the middle of the body.
      if (chest != null) {
        var widthExtent = rightArmPosition.DistanceTo(leftArmPosition) / 2 - (LimbThickness + JointDistance) * scale.X;
        var heightExtent = spineLength / 4;
        var offset = (chestToShoulders - chestToShoulders.Normalized() * heightExtent) / scale.Y + Vector3.ModelFront * ChestForwardOffset;
        var shape = Shape(Shape3DType.Box, offset);
        shape.BoxExtents = GodotSpace.ToQuantum(new Vector3(widthExtent, heightExtent, (LimbThickness + ChestThickness) * scale.Z) / scale);
        var prototype = AddLimb(chest);
        SetPhysics(prototype, shape, ChestMass);
        Connect(prototype, hips, hipsToChest * (midBody - chestPosition), midBody, Vector3.Right, Vector3.ModelFront, -20, 20, 10, 3);
      }

      // The head: a sphere above the head bone, joined to the chest at the head bone (in the chest space).
      if (head != null) {
        var shape = Shape(Shape3DType.Sphere, Vector3.Up * HeadDistance);
        shape.SphereRadius = FP.FromFloat_UNSAFE(HeadSize);
        var prototype = AddLimb(head);
        SetPhysics(prototype, shape, HeadMass);
        if (chest != null) {
          Connect(prototype, chest, Vector3.Zero, Pose(chest).Inverse() * Pose(head).Origin, Vector3.Right, Vector3.ModelFront, -40, 25, 25, 3);
        }
      }

      // The arms: upper arms joined to the chest, forearms to the upper arms.
      if (rightArm != null && rightElbow != null) {
        AddConnectedLimb(rightArm, rightElbow, chest, ArmMass, FixAxis(Pose(rightArm).Basis.Y, Vector3.Up), FixAxis(Pose(rightArm).Basis.Z, Vector3.ModelFront),
          -90, 50, 90, 15);
        if (rightHand != null) {
          AddConnectedLimb(rightElbow, rightHand, rightArm, ElbowMass, FixAxis(Pose(rightElbow).Basis.Z, Vector3.ModelFront),
            FixAxis(Pose(rightElbow).Basis.Y, Vector3.Up), -90, 3, 3, 3);
        }
      }
      if (leftArm != null && leftElbow != null) {
        AddConnectedLimb(leftArm, leftElbow, chest, ArmMass, FixAxis(Pose(leftArm).Basis.Y, Vector3.Up), FixAxis(Pose(leftArm).Basis.Z, Vector3.ModelFront),
          -90, 50, 90, 15);
        if (leftHand != null) {
          AddConnectedLimb(leftElbow, leftHand, leftArm, ElbowMass, FixAxis(Pose(leftElbow).Basis.Z, Vector3.ModelFront),
            FixAxis(Pose(leftElbow).Basis.Y, Vector3.Up), -90, 3, 3, 3);
        }
      }

      // The legs: upper legs joined to the hips, lower legs to the upper legs.
      if (rightLeg != null && rightKnee != null) {
        AddConnectedLimb(rightLeg, rightKnee, hips, LegMass, FixAxis(Pose(rightLeg).Basis.X, Vector3.Right), FixAxis(Pose(rightLeg).Basis.Z, Vector3.ModelFront),
          -50, 90, 50, 3);
        if (rightFoot != null) {
          AddConnectedLimb(rightKnee, rightFoot, rightLeg, KneeMass, FixAxis(Pose(rightKnee).Basis.X, Vector3.Right),
            FixAxis(Pose(rightKnee).Basis.Z, Vector3.ModelFront), -80, 0, 3, 3);
        }
      }
      if (leftLeg != null && leftKnee != null) {
        AddConnectedLimb(leftLeg, leftKnee, hips, LegMass, FixAxis(Pose(leftLeg).Basis.X, Vector3.Right), FixAxis(Pose(leftLeg).Basis.Z, Vector3.ModelFront),
          -50, 90, 50, 3);
        if (leftFoot != null) {
          AddConnectedLimb(leftKnee, leftFoot, leftLeg, KneeMass, FixAxis(Pose(leftKnee).Basis.X, Vector3.Right),
            FixAxis(Pose(leftKnee).Basis.Z, Vector3.ModelFront), -80, 0, 3, 3);
        }
      }
      return limbs;
    }

    /// <summary>Unity's <c>FixAxis</c>: <paramref name="axis"/>, turned to the side of the limb's own <paramref name="limbAxis"/>.</summary>
    static Vector3 FixAxis(Vector3 limbAxis, Vector3 axis) => limbAxis.Dot(axis) > 0 ? axis : -axis;

    /// <summary>A shape config of <paramref name="type"/> at <paramref name="offset"/>, without null fields (DEC-090).</summary>
    static Shape3DConfig Shape(Shape3DType type, Vector3 offset) {
      var shape = new Shape3DConfig { ShapeType = type, PositionOffset = GodotSpace.ToQuantum(offset) };
      AssetPropertyCodec.CreateMissingObjects(shape);
      return shape;
    }

    /// <summary>Enables the collider with <paramref name="shape"/> and the body with its share of the mass and the drag.</summary>
    static void SetPhysics(QuantumEntityPrototype prototype, Shape3DConfig shape, float massPercent) {
      var collider = new PhysicsCollider3DPrototype();
      AssetPropertyCodec.CreateMissingObjects(collider);
      collider.ShapeConfig = shape;
      var body = new PhysicsBody3DPrototype();
      AssetPropertyCodec.CreateMissingObjects(body);
      body.Mass = FP.FromFloat_UNSAFE(massPercent * TotalMass);
      body.Drag = FP.FromFloat_UNSAFE(Drag);
      body.AngularDrag = FP.FromFloat_UNSAFE(Drag);
      prototype.PhysicsCollider3D = collider;
      prototype.PhysicsBody3D = body;
    }

    /// <summary>
    /// Gives the limb a component list with one character joint to the limb node <paramref name="connected"/>, a
    /// sibling: the entity reference is the path <c>../../&lt;connected&gt;</c> from the prototype node (DEC-115).
    /// </summary>
    static void Connect(QuantumEntityPrototype prototype, string connected, Vector3 anchor, Vector3 connectedAnchor, Vector3 twist, Vector3 swing,
      FP lowAngle, FP upperAngle, FP swing1, FP swing2) {
      var config = new Joint3DConfig {
        JointType = JointType3D.CharacterJoint,
        Anchor = GodotSpace.ToQuantum(anchor),
        ConnectedAnchor = GodotSpace.ToQuantum(connectedAnchor),
        SwingAxis = GodotSpace.ToQuantum(swing),
        UseTwistAngleLimits = true,
        TwistAxis = GodotSpace.ToQuantum(twist),
        TwistLowerAngle = lowAngle,
        TwistUpperAngle = upperAngle,
        Swing1AngleLimits = swing1,
        Swing2AngleLimits = swing2,
      };
      AssetPropertyCodec.CreateMissingObjects(config);
      var list = new QuantumComponentList();
      list.Set("Components/count", 1);
      list.Set("Components/0/__type", typeof(PhysicsJoints3DPrototype).FullName);
      ((PhysicsJoints3DPrototype)list.Components[0]).JointConfigs = new[] { config };
      list.Set("Components/0/JointConfigs/0/ConnectedEntity", new NodePath("../../" + connected));
      prototype.Components = list;
    }
  }
}
#endif
