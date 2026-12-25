#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.IO;
  using Godot;

  /// <summary>
  /// Reads an asset index file for an editor tool and owns the instance it loads (DEC-095). <see cref="Refresh"/> reads
  /// the file's bytes and loads it again only when they changed: comparing them takes a fraction of the load (8 ms for
  /// 1000 assets). The instance is loaded past Godot's resource cache (<c>CacheMode.Ignore</c>), never shared and
  /// disposed when replaced, because a cached resource whose C# wrapper the GC collected crashes the editor when it is
  /// loaded again before the wrapper's finalizer ran (Godot defect,
  /// <c>docs/known-godot-issues/godot-dotnet-collected-wrapper-reload-crash.md</c>). Asset files are never loaded.
  /// Editor main thread.
  /// </summary>
  public sealed class QuantumAssetIndexReader : IDisposable {
    /// <summary>The game's asset index, <c>res://QuantumUser/QuantumAssetIndex.tres</c>.</summary>
    public const string ProjectIndexPath = "res://" + QuantumAssetIndexBuilder.IndexFile;

    /// <summary>The bytes of the file that <see cref="Index"/> was loaded from; null when there was no file.</summary>
    byte[] _bytes;

    /// <param name="path">The index file, a <c>res://</c> or <c>user://</c> path.</param>
    public QuantumAssetIndexReader(string path) {
      Path = path;
    }

    /// <summary>The index file.</summary>
    public string Path { get; }

    /// <summary>
    /// The index as the file held it at the last <see cref="Refresh"/>; null before the first, when there is no file or
    /// its arrays do not line up (a bad merge; the builder writes it again). Owned by this reader: callers keep no
    /// reference past the next <see cref="Refresh"/> or <see cref="Dispose"/>.
    /// </summary>
    public QuantumAssetIndex Index { get; private set; }

    /// <summary>
    /// Reads the file and, when its bytes differ from those <see cref="Index"/> was loaded from (or there was no read
    /// yet), disposes the held instance and loads the file again. Returns whether the bytes changed. A file that cannot
    /// be read (missing, or being written) counts as no file; the next call reads it again.
    /// </summary>
    public bool Refresh() {
      byte[] bytes;
      try {
        bytes = File.ReadAllBytes(ProjectSettings.GlobalizePath(Path));
      } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
        bytes = null;
      }
      if (bytes != null && _bytes != null && bytes.AsSpan().SequenceEqual(_bytes)) {
        return false;
      }
      var changed = bytes != null || _bytes != null || Index != null;
      Index?.Dispose();
      Index = null;
      _bytes = bytes;
      if (bytes != null) {
        var resource = ResourceLoader.Load(Path, "", ResourceLoader.CacheMode.Ignore);
        if (resource is QuantumAssetIndex index && index.IsConsistent(out _)) {
          Index = index;
        } else {
          resource?.Dispose();
        }
      }
      return changed;
    }

    /// <summary>Disposes the held instance; the next <see cref="Refresh"/> loads the file again.</summary>
    public void Dispose() {
      Index?.Dispose();
      Index = null;
      _bytes = null;
    }
  }
}
#endif
