namespace Quantum {
  /// <summary>How <see cref="AssetPropertyCodec"/> stores one field.</summary>
  internal enum AssetCodecFieldKind {
    /// <summary>One property holding the value (<see cref="AssetCodecValueKind"/>).</summary>
    Value,
    /// <summary>An array or <c>List&lt;T&gt;</c> of values, one packed-array property.</summary>
    ValueArray,
    /// <summary>A <c>[Serializable]</c> struct or class, or a <c>[SerializeReference]</c> field: its fields as <c>Name/Field</c>.</summary>
    Object,
    /// <summary>An array or <c>List&lt;T&gt;</c> of objects: <c>Name/count</c> and <c>Name/&lt;i&gt;/Field</c>.</summary>
    ObjectArray,
    /// <summary>
    /// A <c>Dictionary&lt;TKey, TValue&gt;</c>: <c>Name/keys</c> (a packed array) and either <c>Name/values</c> (a packed
    /// array, for values of a value kind) or each value under <c>Name/&lt;i&gt;</c>.
    /// </summary>
    Dictionary,
    /// <summary>A field the codec cannot store; it is reported once and left out.</summary>
    Unsupported,
  }
}
