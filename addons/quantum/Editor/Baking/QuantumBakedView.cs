#if TOOLS
namespace Quantum.Editor {
  /// <summary>
  /// One view a bake writes into the Views section of the asset index (AB "The asset index"): the GUID of the
  /// <c>EntityView</c> asset, the path of the root <see cref="QuantumEntityView"/> relative to the scene root, the paths of
  /// the nested members' views (index-aligned with <c>EntityPrototype.Nested</c>; empty but for an entity prototype scene) and the root's
  /// <see cref="EntityViewBindBehaviour"/>. The scene path is the bake's.
  /// </summary>
  internal readonly struct QuantumBakedView {
    public QuantumBakedView(long guid, string root, string[] nested, EntityViewBindBehaviour bindBehaviour) {
      Guid = guid;
      Root = root;
      Nested = nested;
      BindBehaviour = bindBehaviour;
    }

    /// <summary>The view's GUID (<c>AssetGuid.Value</c>).</summary>
    public long Guid { get; }

    /// <summary>The root view's node path, relative to the scene root (<c>.</c> for the root itself).</summary>
    public string Root { get; }

    /// <summary>The nested members' view paths, relative to the scene root.</summary>
    public string[] Nested { get; }

    /// <summary>The root view's bind behaviour.</summary>
    public EntityViewBindBehaviour BindBehaviour { get; }
  }
}
#endif
