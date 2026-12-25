namespace Quantum {
  using System.Collections.Generic;
  using Godot;

  /// <summary>
  /// The skeleton modifier that writes the bones of the <see cref="QuantumRagdollLimbView"/>s bound to one
  /// <see cref="Skeleton3D"/>, the counterpart of the <c>LateUpdate</c> of Unity's <c>QuantumRagdoll</c>. Created on
  /// demand as an internal child of the skeleton, after the skeleton's own modifiers, and kept with it. The skeleton runs
  /// its modifiers in its update, after the animation and after every <c>_Process</c> of the frame (the runner's
  /// <c>Service()</c> and so the views included), before drawing; it restores the unmodified poses afterwards, so an
  /// animation keeps playing underneath and takes over a bone again once its limb is unbound. Main thread; a frame
  /// allocates nothing.
  /// </summary>
  internal partial class RagdollLimbModifier : SkeletonModifier3D {
    /// <summary>The registered limbs, sorted by bone depth, so a parent bone is written before its children.</summary>
    readonly List<QuantumRagdollLimbView> _limbs = new();

    /// <summary>The modifier of <paramref name="skeleton"/>, created when it has none.</summary>
    internal static RagdollLimbModifier Of(Skeleton3D skeleton) {
      for (int i = 0, count = skeleton.GetChildCount(true); i < count; ++i) {
        if (skeleton.GetChild(i, true) is RagdollLimbModifier modifier) {
          return modifier;
        }
      }
      var created = new RagdollLimbModifier { Name = nameof(RagdollLimbModifier) };
      skeleton.AddChild(created, false, InternalMode.Back);
      return created;
    }

    /// <summary>Registers <paramref name="limb"/> after the limbs of its bone depth and above.</summary>
    internal void Add(QuantumRagdollLimbView limb) {
      var index = _limbs.Count;
      while (index > 0 && _limbs[index - 1].BoneDepth > limb.BoneDepth) {
        --index;
      }
      _limbs.Insert(index, limb);
    }

    internal void Remove(QuantumRagdollLimbView limb) {
      _limbs.Remove(limb);
    }

    /// <summary>
    /// Writes every registered limb's bone, parents first. A limb freed by game code without being unbound, or whose
    /// limb node is gone, is dropped.
    /// </summary>
    public override void _ProcessModificationWithDelta(double delta) {
      var skeleton = GetSkeleton();
      if (skeleton == null || _limbs.Count == 0) {
        return;
      }
      var toSkeleton = skeleton.GlobalTransform.AffineInverse();
      for (var i = 0; i < _limbs.Count; ++i) {
        var limb = _limbs[i];
        if (!IsInstanceValid(limb) || !limb.WriteBone(skeleton, toSkeleton)) {
          _limbs.RemoveAt(i--);
        }
      }
    }
  }
}
