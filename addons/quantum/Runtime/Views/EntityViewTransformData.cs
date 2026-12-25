namespace Quantum {
  using System.Runtime.InteropServices;

  /// <summary>
  /// One tick of an entity's transform in <see cref="EntityViewTransformHistory"/>, a port of Unity's
  /// <c>QuantumEntityViewTransformData</c> without the 2D vertical component, which a <c>Node2D</c> target does not
  /// show. A union: the <see cref="Transform2D"/> overlays the <see cref="Transform3D"/>, and the view that reads the
  /// entry knows which one it holds (its target is a <c>Node2D</c> or a <c>Node3D</c>).
  /// </summary>
  [StructLayout(LayoutKind.Explicit)]
  internal struct EntityViewTransformData {
    /// <summary>The entity's <c>Transform3D</c>, for a view whose target is a <c>Node3D</c>.</summary>
    [FieldOffset(0)] public Transform3D Transform3D;

    /// <summary>The entity's <c>Transform2D</c>, for a view whose target is a <c>Node2D</c>.</summary>
    [FieldOffset(0)] public Transform2D Transform2D;

    /// <summary>The tick (frame number) the transform was read from.</summary>
    [FieldOffset(Quantum.Transform3D.SIZE)] public int Tick;

    /// <summary>Whether the entity had the transform in that tick.</summary>
    [FieldOffset(Quantum.Transform3D.SIZE + 4)] public bool IsValid;

    /// <summary>The entity's <c>Transform2D</c> or <c>Transform3D</c> in <paramref name="frame"/>, stamped with its tick.</summary>
    public static EntityViewTransformData Read(Frame frame, EntityRef entity, bool is2D) {
      var entry = new EntityViewTransformData { Tick = frame.Number };
      entry.IsValid = is2D ? frame.TryGet(entity, out entry.Transform2D) : frame.TryGet(entity, out entry.Transform3D);
      return entry;
    }
  }
}
