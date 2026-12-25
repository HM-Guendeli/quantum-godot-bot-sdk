#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;

  /// <summary>The outcome of one <see cref="QuantumSceneBaker.Bake"/> or <see cref="QuantumSceneBaker.BakeAll"/>.</summary>
  public sealed class QuantumBakeResult {
    public QuantumBakeResult(IReadOnlyList<string> errors, IReadOnlyList<string> warnings, IReadOnlyList<string> bakedScenes,
      IReadOnlyList<string> removedScenes, IReadOnlyList<string> writtenFiles, IReadOnlyList<string> deletedFiles, bool indexWritten, int assetCount,
      TimeSpan elapsed) {
      Errors = errors;
      Warnings = warnings;
      BakedScenes = bakedScenes;
      RemovedScenes = removedScenes;
      WrittenFiles = writtenFiles;
      DeletedFiles = deletedFiles;
      IndexWritten = indexWritten;
      AssetCount = assetCount;
      Elapsed = elapsed;
    }

    /// <summary><see langword="true"/> when no bake and the index rebuild found no error.</summary>
    public bool Success => Errors.Count == 0;

    /// <summary>
    /// One line per error, each starting with the scene or file it is about and <c>": "</c>, as
    /// <see cref="QuantumAssetIndexBuildResult.Errors"/> does (the asset panel shows that file); bake errors first, then
    /// the index builder's.
    /// </summary>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>
    /// One line per warning about a scene the bake read, each starting with the scene and <c>": "</c>, in path order. A
    /// warning does not stop the scene's bake.
    /// </summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>The scenes whose record was written (unchanged or not), in path order.</summary>
    public IReadOnlyList<string> BakedScenes { get; }

    /// <summary>The scenes whose record was removed: deleted, or no longer a baked scene.</summary>
    public IReadOnlyList<string> RemovedScenes { get; }

    /// <summary>The output files written because their content changed.</summary>
    public IReadOnlyList<string> WrittenFiles { get; }

    /// <summary>The output files deleted: dropped by their scene, or claimed by no record ("Bake all scenes").</summary>
    public IReadOnlyList<string> DeletedFiles { get; }

    /// <summary>Whether the index file was written, by the baker or by the index rebuild that follows it.</summary>
    public bool IndexWritten { get; }

    /// <summary>The number of entries in the index's Assets section after the rebuild.</summary>
    public int AssetCount { get; }

    /// <summary>Wall-clock time of the bake, the index rebuild included.</summary>
    public TimeSpan Elapsed { get; }
  }
}
#endif
