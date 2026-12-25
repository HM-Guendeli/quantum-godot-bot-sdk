#if TOOLS
namespace Quantum.Editor {
  /// <summary>
  /// One error or warning of a <see cref="QtnCodeGen"/> run. Parse errors carry the <c>.qtn</c> path and a 1-based
  /// line and column; the generator's semantic errors carry the path <c>&lt;unknown&gt;</c> and line 0, and are
  /// reported as they are.
  /// </summary>
  public readonly struct QtnCodeGenDiagnostic {
    public QtnCodeGenDiagnostic(bool isError, string path, int line, int column, string message) {
      IsError = isError;
      Path = path ?? "";
      Line = line;
      Column = column;
      Message = message ?? "";
    }

    /// <summary><see langword="true"/> for an error (nothing was written), <see langword="false"/> for a warning.</summary>
    public bool IsError { get; }

    /// <summary>The <c>.qtn</c> file, as the generator reports it; empty when the diagnostic has no file.</summary>
    public string Path { get; }

    /// <summary>1-based line; 0 when the generator gives no position.</summary>
    public int Line { get; }

    /// <summary>1-based column; 0 when the generator gives no position.</summary>
    public int Column { get; }

    /// <summary>
    /// The message: the first line of the generator's message for errors and warnings in <c>.qtn</c> code (the rest
    /// repeats the position and the source line), the whole exception for an unexpected failure.
    /// </summary>
    public string Message { get; }

    /// <summary>
    /// <c>path(line,column): error: message</c>, the format IDEs and MSBuild use; the position is left out when the
    /// generator gives none, the path when there is none.
    /// </summary>
    public override string ToString() {
      var severity = IsError ? "error" : "warning";
      if (Path.Length == 0) {
        return $"{severity}: {Message}";
      }
      return Line > 0 ? $"{Path}({Line},{Column}): {severity}: {Message}" : $"{Path}: {severity}: {Message}";
    }
  }
}
#endif
