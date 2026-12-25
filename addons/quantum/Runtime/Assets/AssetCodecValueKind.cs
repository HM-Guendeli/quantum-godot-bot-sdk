namespace Quantum {
  /// <summary>
  /// The value kinds of <see cref="AssetPropertyCodec"/>: what a <see cref="AssetCodecFieldKind.Value"/> field or the
  /// element of a <see cref="AssetCodecFieldKind.ValueArray"/> field holds. An enum has the kind of its underlying type.
  /// </summary>
  internal enum AssetCodecValueKind {
    Bool,
    SByte,
    Byte,
    Int16,
    UInt16,
    Char,
    Int32,
    UInt32,
    Int64,
    UInt64,
    Single,
    Double,
    String,
    /// <summary><c>FP</c>, stored as its raw value.</summary>
    FP,
    /// <summary><c>AssetGuid</c>, stored as its value.</summary>
    AssetGuid,
    /// <summary><c>AssetRef</c> or <c>AssetRef&lt;T&gt;</c>, stored as the GUID's value.</summary>
    AssetRef,
    /// <summary>
    /// <c>MapEntityId</c>, stored as its <c>RawValue</c>; a node path in entity-reference mode
    /// (<see cref="EntityReferencePaths"/>).
    /// </summary>
    MapEntityId,
  }
}
