#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;

  /// <summary>The outcome of one <see cref="QtnCodeGen.Run"/>.</summary>
  public sealed class QtnCodeGenResult {
    public QtnCodeGenResult(IReadOnlyList<string> qtnFiles, IReadOnlyList<QtnCodeGenDiagnostic> diagnostics,
      IReadOnlyList<string> writtenFiles, IReadOnlyList<string> deletedFiles, TimeSpan elapsed) {
      QtnFiles = qtnFiles;
      Diagnostics = diagnostics;
      WrittenFiles = writtenFiles;
      DeletedFiles = deletedFiles;
      Elapsed = elapsed;
    }

    /// <summary><see langword="true"/> when the run has no error diagnostic.</summary>
    public bool Success => !Diagnostics.Any(d => d.IsError);

    /// <summary>The <c>.qtn</c> files the generator read, full paths, in the order passed to it.</summary>
    public IReadOnlyList<string> QtnFiles { get; }

    /// <summary>Errors and warnings, in the order they were reported.</summary>
    public IReadOnlyList<QtnCodeGenDiagnostic> Diagnostics { get; }

    /// <summary>Files written or renamed, full paths. Empty when nothing changed or the run failed.</summary>
    public IReadOnlyList<string> WrittenFiles { get; }

    /// <summary>Orphaned files deleted, full paths.</summary>
    public IReadOnlyList<string> DeletedFiles { get; }

    /// <summary>Wall-clock time of the run.</summary>
    public TimeSpan Elapsed { get; }
  }
}
#endif
