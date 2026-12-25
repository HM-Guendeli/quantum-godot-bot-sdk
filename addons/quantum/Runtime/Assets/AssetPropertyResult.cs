namespace Quantum {
  /// <summary>The outcome of <see cref="AssetPropertyCodec.TrySet"/>.</summary>
  public enum AssetPropertyResult {
    /// <summary>The name is not a property of the root object; nothing changed.</summary>
    Unknown,
    /// <summary>The name is a property, but the value is not valid for it; nothing changed and the error says why.</summary>
    Rejected,
    /// <summary>The value was set.</summary>
    Set,
    /// <summary>The value was set and the property list changed: an array count or a <c>__type</c>.</summary>
    ListChanged,
  }
}
