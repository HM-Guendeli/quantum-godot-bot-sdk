#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using System.Diagnostics;
  using System.IO;
  using System.Linq;
  using Quantum.CodeGen;

  /// <summary>
  /// One run of the release's <c>.qtn</c> code generator over a game: every <c>*.qtn</c> under <c>QuantumUser/</c>
  /// into <c>QuantumUser/Simulation/Generated/</c>. A port of Unity's <c>QuantumCodeGenQtn.Run</c>
  /// (<c>PKG/Editor/CodeGen/QuantumCodeGenQtn.cs:53-147</c>) without its settings asset, MVID check, logging and view
  /// folder (DEC-047): the Unity output kinds are dropped, the options are fixed. The generator is called in-process,
  /// as shipped (DEC-030). Nothing is written on an error, so the previous <c>Generated/</c> stays; nothing is printed,
  /// the caller reports <see cref="QtnCodeGenResult.Diagnostics"/>.
  /// Thread: the editor main thread (the generator parses in parallel internally).
  /// </summary>
  public static class QtnCodeGen {
    /// <summary>The folder searched for <c>.qtn</c> files, relative to the game folder.</summary>
    public const string QtnFolder = "QuantumUser";

    /// <summary>The output folder, relative to the game folder.</summary>
    public const string OutputFolder = "QuantumUser/Simulation/Generated";

    const string SimulationFolder = "QuantumUser/Simulation";
    const string QtnPattern = "*.qtn";
    static readonly char[] LineBreaks = { '\r', '\n' };

    /// <summary>
    /// The generator options: Unity's default (<c>new GeneratorOptions()</c>,
    /// <c>QuantumCodeGenQtnSettings.cs:39</c>) with a fixed <c>NewLine</c>, so the output is the same on every OS.
    /// CRLF is what Unity and the committed <c>Generated/</c> folders have on Windows.
    /// </summary>
    public static GeneratorOptions CreateOptions() {
      return new GeneratorOptions { NewLine = GeneratorNewLineStyle.CRLF };
    }

    /// <summary>
    /// Generates the simulation code of the game in <paramref name="projectDir"/> (the folder holding
    /// <c>QuantumUser/</c>). Never throws for a generator or file error: each becomes an error diagnostic.
    /// </summary>
    public static QtnCodeGenResult Run(string projectDir) {
      if (string.IsNullOrEmpty(projectDir)) {
        throw new ArgumentException("The game folder is required.", nameof(projectDir));
      }

      var stopwatch = Stopwatch.StartNew();
      var diagnostics = new List<QtnCodeGenDiagnostic>();
      var written = new List<string>();
      var deleted = new List<string>();
      var qtnFiles = Array.Empty<string>();

      var simulationDir = Path.GetFullPath(Path.Combine(projectDir, SimulationFolder));
      if (!Directory.Exists(simulationDir)) {
        diagnostics.Add(new QtnCodeGenDiagnostic(true, simulationDir, 0, 0,
          $"{SimulationFolder}/ not found: not a Quantum game folder (copy addons/quantum/Templates/Game/ into it)"));
        return new QtnCodeGenResult(qtnFiles, diagnostics, written, deleted, stopwatch.Elapsed);
      }

      try {
        // Unity orders the .qtn assets by file name; the full path breaks ties, so the order is the same everywhere.
        qtnFiles = Directory.GetFiles(Path.GetFullPath(Path.Combine(projectDir, QtnFolder)), QtnPattern, SearchOption.AllDirectories)
          .OrderBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
          .ThenBy(path => path, StringComparer.Ordinal)
          .ToArray();

        var outputs = Generate(qtnFiles, diagnostics);
        if (outputs != null) {
          GeneratedFileWriter.Write(Path.GetFullPath(Path.Combine(projectDir, OutputFolder)), outputs.Where(f => !IsUnityKind(f.Kind)), written, deleted);
        }
      } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException) {
        diagnostics.Add(new QtnCodeGenDiagnostic(true, "", 0, 0, e.Message));
      }

      return new QtnCodeGenResult(qtnFiles, diagnostics, written, deleted, stopwatch.Elapsed);
    }

    /// <summary>The generator's output, or <see langword="null"/> after adding its errors to <paramref name="diagnostics"/>.</summary>
    static List<GeneratorOutputFile> Generate(string[] qtnFiles, List<QtnCodeGenDiagnostic> diagnostics) {
      try {
        // Warnings may come from the generator's parsing threads.
        return Generator.Generate(qtnFiles, CreateOptions(), warning => {
          var diagnostic = new QtnCodeGenDiagnostic(false, warning.Path, warning.Position?.Item1 ?? 0, warning.Position?.Item2 ?? 0, FirstLine(warning.Message));
          lock (diagnostics) {
            diagnostics.Add(diagnostic);
          }
        }).ToList();
      } catch (AggregateException e) {
        // The generator parses the files in parallel, so parse errors arrive wrapped (R001 F3).
        foreach (var inner in e.Flatten().InnerExceptions) {
          diagnostics.Add(ToDiagnostic(inner));
        }
      } catch (Exception e) {
        diagnostics.Add(ToDiagnostic(e));
      }
      return null;
    }

    static QtnCodeGenDiagnostic ToDiagnostic(Exception e) {
      if (e is CompileError error) {
        // The message repeats the position and the source snippet after its first line.
        return new QtnCodeGenDiagnostic(true, error.Path, error.Position?.Item1 ?? 0, error.Position?.Item2 ?? 0, FirstLine(error.Message));
      }
      // Anything else is a generator or file defect: keep the whole exception for the report.
      return new QtnCodeGenDiagnostic(true, "", 0, 0, e.ToString());
    }

    static string FirstLine(string message) {
      if (string.IsNullOrEmpty(message)) {
        return "";
      }
      var end = message.IndexOfAny(LineBreaks);
      return end < 0 ? message : message.Substring(0, end);
    }

    /// <summary>Unity routes these to its view folder; their types are MonoBehaviours (R001 F5).</summary>
    static bool IsUnityKind(GeneratorOutputFileKind kind) {
      switch (kind) {
        case GeneratorOutputFileKind.UnityPrototypeAdapters:
        case GeneratorOutputFileKind.UnityPrototypeWrapper:
        case GeneratorOutputFileKind.UnityLegacyAssetBase:
          return true;
        default:
          return false;
      }
    }
  }
}
#endif
