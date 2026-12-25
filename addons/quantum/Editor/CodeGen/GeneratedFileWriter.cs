#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using System.IO;
  using Quantum.CodeGen;

  /// <summary>
  /// Writes the generator's output files into one folder: Unity's <c>QuantumCodeGenQtn.UpdateScriptsDirectory</c>,
  /// ported (<c>PKG/Editor/CodeGen/QuantumCodeGenQtn.cs:182-271</c>, DEC-047). A file with several
  /// <see cref="GeneratorOutputFile.Contents"/> becomes <c>Name.cs</c>, <c>Name.Part2.cs</c>, ...; a missing file is
  /// first renamed from one of its <see cref="GeneratorOutputFile.FormerNames"/>; a file whose content is unchanged is
  /// not touched, so it causes no rebuild; every other <c>*.cs</c> in the folder is deleted as orphaned. Godot's
  /// <c>.cs.uid</c> files take the place of Unity's <c>.meta</c> files: they move and go with their script.
  /// Unity's user-folder output is not ported: only the Unity kinds use it, and they are dropped (DEC-047).
  /// Thread: the caller's.
  /// </summary>
  public static class GeneratedFileWriter {
    const string ScriptExtension = ".cs";
    const string UidExtension = ".uid";
    // Rejected on every OS: Linux's invalid file name characters are only '/' and '\0'.
    static readonly char[] PathCharacters = { '/', '\\', ':' };

    /// <summary>
    /// Updates <paramref name="outputDir"/> (created if missing) to hold exactly <paramref name="files"/>. Every file
    /// is checked first, so an invalid output (a name that is not a plain <c>.cs</c> file name, a file generated
    /// twice, a user folder) throws <see cref="InvalidOperationException"/> before anything is written. Adds the full
    /// path of every written or renamed file to <paramref name="written"/> and of every deleted one to
    /// <paramref name="deleted"/>; on an IO error they hold what was done before it.
    /// </summary>
    public static void Write(string outputDir, IEnumerable<GeneratorOutputFile> files, ICollection<string> written, ICollection<string> deleted) {
      if (outputDir == null) {
        throw new ArgumentNullException(nameof(outputDir));
      }
      if (files == null) {
        throw new ArgumentNullException(nameof(files));
      }

      // Windows and macOS file systems ignore case, so two names that differ only in case are the same file.
      var generatedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      var outputs = new List<(string FileName, string Contents, string[] FormerNames)>();
      foreach (var file in files) {
        if (!string.IsNullOrEmpty(file.UserFolder)) {
          throw new InvalidOperationException($"{file.Name}: output to a user folder ({file.UserFolder}) is not supported");
        }
        CheckFileName(file.Name);
        var formerNames = file.FormerNames ?? Array.Empty<string>();
        foreach (var formerName in formerNames) {
          CheckFileName(formerName);
        }
        for (var i = 0; i < file.Contents?.Length; ++i) {
          if (string.IsNullOrEmpty(file.Contents[i])) {
            continue;
          }
          var fileName = AppendFileIndex(file.Name, i);
          if (!generatedFiles.Add(fileName)) {
            throw new InvalidOperationException($"File already generated: {fileName}");
          }
          outputs.Add((fileName, file.Contents[i], formerNames));
        }
      }

      Directory.CreateDirectory(outputDir);
      foreach (var (fileName, contents, formerNames) in outputs) {
        UpdateFile(outputDir, fileName, contents, formerNames, written);
      }

      foreach (var path in Directory.GetFiles(outputDir, "*" + ScriptExtension)) {
        var fileName = Path.GetFileName(path);
        if (!string.Equals(Path.GetExtension(fileName), ScriptExtension, StringComparison.OrdinalIgnoreCase) || generatedFiles.Contains(fileName)) {
          continue;
        }
        File.Delete(path);
        File.Delete(path + UidExtension); // no-op when missing
        deleted.Add(path);
      }
    }

    static void UpdateFile(string outputDir, string fileName, string contents, string[] formerNames, ICollection<string> written) {
      var outputPath = Path.Combine(outputDir, fileName);
      var changed = false;
      if (formerNames.Length > 0 && !File.Exists(outputPath)) {
        // The first former name that exists is renamed, so the file keeps its .uid (Unity: its .meta).
        foreach (var formerName in formerNames) {
          var formerPath = Path.Combine(outputDir, formerName);
          if (File.Exists(formerPath)) {
            File.Move(formerPath, outputPath);
            if (File.Exists(formerPath + UidExtension) && !File.Exists(outputPath + UidExtension)) {
              File.Move(formerPath + UidExtension, outputPath + UidExtension);
            }
            changed = true;
            break;
          }
        }
      }

      if (!File.Exists(outputPath) || !string.Equals(File.ReadAllText(outputPath), contents, StringComparison.Ordinal)) {
        File.WriteAllText(outputPath, contents);
        changed = true;
      }
      if (changed) {
        written.Add(outputPath);
      }
    }

    /// <summary>Unity's <c>AppendFileIndex</c>: part 0 keeps the name, part i becomes <c>Name.Part{i+1}.cs</c>.</summary>
    static string AppendFileIndex(string fileName, int index) {
      return index == 0 ? fileName : $"{Path.GetFileNameWithoutExtension(fileName)}.Part{index + 1}{Path.GetExtension(fileName)}";
    }

    /// <summary>Output names come from <c>.qtn</c> content; only plain <c>*.cs</c> names inside the folder are written.</summary>
    static void CheckFileName(string fileName) {
      if (string.IsNullOrEmpty(fileName)
        || fileName != Path.GetFileName(fileName)
        || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
        || fileName.IndexOfAny(PathCharacters) >= 0
        || !string.Equals(Path.GetExtension(fileName), ScriptExtension, StringComparison.OrdinalIgnoreCase)
        || fileName.Length == ScriptExtension.Length) {
        throw new InvalidOperationException($"Invalid generated file name: '{fileName}'");
      }
    }
  }
}
#endif
