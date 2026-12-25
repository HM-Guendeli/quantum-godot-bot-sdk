#if TOOLS
namespace Quantum.Editor {
  /// <summary>
  /// What every static of one body shares (<see cref="StaticsBaker"/>): the body's name and Quantum layer, whether it is
  /// an <c>Area</c> (a trigger), and the settings of its <see cref="QuantumStaticCollider"/> marker, Quantum's defaults
  /// for a body without one. Makes each static's data as Unity's <c>MakeStaticData</c> does, without the tag Godot lacks.
  /// </summary>
  internal readonly struct StaticBodySettings {
    public StaticBodySettings(string name, int layer, bool trigger, QuantumStaticCollider marker) {
      Name = name;
      Layer = layer;
      Trigger = trigger;
      MutableMode = marker?.MutableMode ?? PhysicsCommon.StaticColliderMutableMode.Immutable;
      UserAsset = new AssetRef(new AssetGuid(marker?.UserAsset ?? 0));
      PhysicsMaterial = new AssetRef<PhysicsMaterial>(new AssetGuid(marker?.PhysicsMaterial ?? 0));
    }

    /// <summary>The body's name, each static's <c>StaticColliderData.Name</c>.</summary>
    public string Name { get; }

    /// <summary>The Quantum layer: the index of the one bit set in the body's <c>collision_layer</c>.</summary>
    public int Layer { get; }

    /// <summary>Whether the body is an <c>Area</c>, whose statics are triggers.</summary>
    public bool Trigger { get; }

    /// <summary>The marker's <see cref="QuantumStaticCollider.MutableMode"/>.</summary>
    public PhysicsCommon.StaticColliderMutableMode MutableMode { get; }

    /// <summary>The marker's <see cref="QuantumStaticCollider.UserAsset"/>.</summary>
    public AssetRef UserAsset { get; }

    /// <summary>The marker's <see cref="QuantumStaticCollider.PhysicsMaterial"/>, each static's <c>PhysicsMaterial</c>.</summary>
    public AssetRef<PhysicsMaterial> PhysicsMaterial { get; }

    /// <summary>The <c>StaticColliderData</c> of the body's static with the collider index <paramref name="index"/>.</summary>
    public StaticColliderData Data(int index) {
      return new StaticColliderData {
        Asset = UserAsset,
        Name = Name,
        Layer = Layer,
        IsTrigger = Trigger,
        ColliderIndex = index,
        MutableMode = MutableMode,
      };
    }
  }
}
#endif
