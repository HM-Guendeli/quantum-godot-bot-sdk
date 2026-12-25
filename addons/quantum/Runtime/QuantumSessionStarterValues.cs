namespace Quantum {
  using System;

  /// <summary>
  /// The values <see cref="QuantumSessionStarter"/> stores, as one root object of <see cref="AssetPropertyCodec"/>: its
  /// fields make the property paths <c>RuntimeConfig/...</c>, <c>Players/count</c> and <c>Players/&lt;i&gt;/...</c>. Main
  /// thread only, like the node.
  /// </summary>
  [Serializable]
  internal sealed class QuantumSessionStarterValues {
    /// <summary>The runtime config the starter copies for each start.</summary>
    public RuntimeConfig RuntimeConfig = new RuntimeConfig();

    /// <summary>The local players, added to slots 0, 1, ... after the start.</summary>
    public RuntimePlayer[] Players = Array.Empty<RuntimePlayer>();
  }
}
