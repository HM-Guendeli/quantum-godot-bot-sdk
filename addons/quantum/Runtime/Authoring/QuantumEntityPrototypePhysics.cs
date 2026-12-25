namespace Quantum {
  using System;
  using Quantum.Prototypes;

  /// <summary>
  /// The physics settings <see cref="QuantumEntityPrototype"/> edits on the node, as one root object of
  /// <see cref="AssetPropertyCodec"/>: each field is one inspector group and the prefix of its properties
  /// (<c>PhysicsCollider3D/ShapeConfig/ShapeType</c>). A null field is a disabled group, which stores nothing. One thread
  /// at a time, like the node.
  /// </summary>
  [Serializable]
  internal sealed class QuantumEntityPrototypePhysics {
    public PhysicsCollider2DPrototype PhysicsCollider2D;
    public PhysicsBody2DPrototype PhysicsBody2D;
    public PhysicsCallbacks2DPrototype PhysicsCallbacks2D;
    public PhysicsCollider3DPrototype PhysicsCollider3D;
    public PhysicsBody3DPrototype PhysicsBody3D;
    public PhysicsCallbacks3DPrototype PhysicsCallbacks3D;
  }
}
