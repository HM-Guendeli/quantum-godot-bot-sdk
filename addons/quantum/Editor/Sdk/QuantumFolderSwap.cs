#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using System.IO;

  /// <summary>
  /// Replaces a folder with new contents as one rename (the SDK update's <c>Sdk/</c>, the addon upgrade's
  /// <c>addons/quantum/</c>): the files are written to a staging folder next to it, then the folder is renamed to a
  /// "previous" folder and the staging folder to the folder; if the second rename fails, the first is undone. The two
  /// helper folders are hidden (leading dot), so Godot does not scan them and MSBuild's default items do not compile
  /// them. No state; caller's thread.
  /// </summary>
  public static class QuantumFolderSwap {
    /// <summary>
    /// Writes <paramref name="files"/> (paths relative to the folder, <c>/</c>-separated and checked by the caller) to
    /// <paramref name="staging"/>, then swaps it in for <paramref name="folder"/>, whose old contents end up in
    /// <paramref name="previous"/>; the caller deletes that when it is done. Leftovers of an interrupted earlier swap
    /// are deleted first. A failure leaves <paramref name="folder"/> as it was, deletes the staging folder when it
    /// can and throws.
    /// </summary>
    public static void Replace(string folder, string staging, string previous, IEnumerable<KeyValuePair<string, byte[]>> files) {
      DeleteDirectory(staging);
      DeleteDirectory(previous);
      try {
        var root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
        foreach (var (path, content) in files) {
          var target = Path.GetFullPath(Path.Combine(staging, path));
          if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidDataException($"'{path}' leaves the folder.");
          }
          Directory.CreateDirectory(Path.GetDirectoryName(target));
          File.WriteAllBytes(target, content);
        }

        if (Directory.Exists(folder)) {
          Directory.Move(folder, previous);
        }
        try {
          Directory.Move(staging, folder);
        } catch (Exception) {
          if (Directory.Exists(previous)) {
            Directory.Move(previous, folder);
          }
          throw;
        }
      } catch (Exception) {
        try {
          DeleteDirectory(staging);
        } catch (Exception e) when (IsExpected(e)) {
          // Left for the next swap, which deletes it first; the original failure is what the caller reports.
        }
        throw;
      }
    }

    /// <summary>Deletes <paramref name="path"/> with everything in it, if it exists.</summary>
    public static void DeleteDirectory(string path) {
      if (Directory.Exists(path)) {
        Directory.Delete(path, recursive: true);
      }
    }

    /// <summary>
    /// The failures a file update reports instead of crashing: I/O and access errors, refused data and bad paths.
    /// </summary>
    public static bool IsExpected(Exception e) {
      return e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException
        or ArgumentException;
    }
  }
}
#endif
