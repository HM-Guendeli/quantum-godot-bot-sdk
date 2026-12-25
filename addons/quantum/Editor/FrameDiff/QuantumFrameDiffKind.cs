#if TOOLS
namespace Quantum.Editor {
  /// <summary>How one line of a dump compares with the reference dump's line in the same row of a <see cref="QuantumFrameDiff"/>.</summary>
  internal enum QuantumFrameDiffKind {
    /// <summary>The same text, or both rows empty.</summary>
    Same,

    /// <summary>Both dumps have a line here, with different text.</summary>
    Modified,

    /// <summary>Only this dump has a line here.</summary>
    Added,

    /// <summary>Only the reference dump has a line here.</summary>
    Removed,
  }
}
#endif
