#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using System.IO;
  using Godot;

  /// <summary>
  /// Upgrades the addon from its zip or tgz (DEC-150): checks the whole archive in memory with
  /// <see cref="QuantumArchive"/>, then replaces <c>addons/quantum/</c> with the archive's files through
  /// <see cref="QuantumFolderSwap"/>. The archive holds <c>addons/quantum/...</c> and nothing else, with
  /// <c>addons/quantum/plugin.cfg</c>. Nothing outside <c>addons/quantum/</c> is written except the two hidden helper
  /// folders of the swap in <c>addons/</c>, which are gone afterwards: the game's code, <c>QuantumUser/</c>,
  /// <c>Quantum.Dotnet/</c> and settings stay as they are. Editor main thread (the "Project → Tools → Quantum → Upgrade
  /// Quantum from archive…" entry); the work is synchronous.
  /// </summary>
  public static class QuantumAddonUpgrader {
    /// <summary>The folder every file of an addon archive is in.</summary>
    public const string ArchiveRoot = "addons/quantum/";

    /// <summary>The file that makes an archive an addon archive.</summary>
    public const string PluginFile = "plugin.cfg";

    const string AddonResourcePath = "res://addons/quantum";

    /// <summary>The new addon is written here first, next to the old one.</summary>
    const string StagingFolder = ".quantum-upgrade";

    /// <summary>The old addon during the swap, deleted after it.</summary>
    const string PreviousFolder = ".quantum-previous";

    /// <summary>Upgrades the addon of the open project, <c>res://addons/quantum</c>, from <paramref name="archivePath"/>.</summary>
    public static QuantumAddonUpgradeResult Upgrade(string archivePath) {
      return Upgrade(archivePath, ProjectSettings.GlobalizePath(AddonResourcePath));
    }

    /// <summary>Replaces the addon folder <paramref name="addonDir"/> with the files of the zip or tgz <paramref name="archivePath"/>.</summary>
    public static QuantumAddonUpgradeResult Upgrade(string archivePath, string addonDir) {
      var result = new QuantumAddonUpgradeResult { ArchivePath = archivePath };
      addonDir = Path.GetFullPath(addonDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
      var addonsDir = Path.GetDirectoryName(addonDir);

      SortedDictionary<string, byte[]> files;
      try {
        files = ReadArchive(archivePath);
      } catch (Exception e) when (QuantumFolderSwap.IsExpected(e)) {
        result.Error = $"{e.Message} Nothing was changed.";
        return result;
      }

      var previous = Path.Combine(addonsDir, PreviousFolder);
      try {
        QuantumFolderSwap.Replace(addonDir, Path.Combine(addonsDir, StagingFolder), previous, files);
      } catch (Exception e) when (QuantumFolderSwap.IsExpected(e)) {
        result.Error = $"Replacing addons/quantum/ failed; it is unchanged: {e.Message}";
        return result;
      }
      result.FileCount = files.Count;

      try {
        QuantumFolderSwap.DeleteDirectory(previous);
      } catch (Exception e) when (QuantumFolderSwap.IsExpected(e)) {
        result.Error = $"addons/quantum/ was replaced ({files.Count} files), but deleting the old addon in "
          + $"addons/{PreviousFolder}/ failed: {e.Message} The next upgrade deletes it. Rebuild the project, then restart the editor.";
      }
      return result;
    }

    /// <summary>
    /// The files of the archive by their path inside <c>addons/quantum/</c>, after every check: the entry checks of
    /// <see cref="QuantumArchive"/>, every file under <see cref="ArchiveRoot"/>, a <see cref="PluginFile"/>, and no two
    /// paths that differ only in case (one file on Windows).
    /// </summary>
    static SortedDictionary<string, byte[]> ReadArchive(string archivePath) {
      SortedDictionary<string, byte[]> entries;
      using (var stream = File.OpenRead(archivePath)) {
        var remaining = QuantumArchive.MaxTotalBytes;
        entries = QuantumArchive.Read(stream, "the archive", _ => true, ref remaining);
      }
      var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
      var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach (var (path, content) in entries) {
        if (!path.StartsWith(ArchiveRoot, StringComparison.Ordinal)) {
          throw new InvalidDataException($"'{path}' is not in {ArchiveRoot}: this is not a Quantum addon archive.");
        }
        var relative = path.Substring(ArchiveRoot.Length);
        if (!paths.Add(relative)) {
          throw new InvalidDataException($"Two files of the archive map to '{path}' (they differ only in case).");
        }
        files.Add(relative, content);
      }
      if (!files.ContainsKey(PluginFile)) {
        throw new InvalidDataException($"The archive has no {ArchiveRoot}{PluginFile}: this is not a Quantum addon archive.");
      }
      return files;
    }
  }
}
#endif
