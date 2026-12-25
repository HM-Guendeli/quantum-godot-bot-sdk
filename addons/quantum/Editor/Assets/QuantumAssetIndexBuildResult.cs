#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;

  /// <summary>The outcome of one <see cref="QuantumAssetIndexBuilder.Rebuild"/>.</summary>
  public sealed class QuantumAssetIndexBuildResult {
    public QuantumAssetIndexBuildResult(IReadOnlyList<string> errors, int assetCount, bool written, TimeSpan elapsed) {
      Errors = errors;
      AssetCount = assetCount;
      Written = written;
      Elapsed = elapsed;
    }

    /// <summary><see langword="true"/> when the rebuild found no error.</summary>
    public bool Success => Errors.Count == 0;

    /// <summary>
    /// One line per error, in file path order, each starting with the file it is about and <c>": "</c> (the asset panel
    /// shows that file; <see cref="QuantumAssetPanel.SplitError"/>) and naming any other file in its message.
    /// </summary>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>The number of entries in the Assets section.</summary>
    public int AssetCount { get; }

    /// <summary>Whether the index file was written; false when the Assets section was unchanged.</summary>
    public bool Written { get; }

    /// <summary>Wall-clock time of the rebuild.</summary>
    public TimeSpan Elapsed { get; }
  }
}
#endif
