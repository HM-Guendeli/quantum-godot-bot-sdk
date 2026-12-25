#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using System.Diagnostics;
  using System.Globalization;
  using System.IO;
  using System.Linq;
  using System.Text;
  using Godot;

  /// <summary>
  /// Builds the Assets section of the <see cref="QuantumAssetIndex"/> (AB "The asset index"). It reads the project's
  /// <c>.tres</c> files as plain text and never loads them: a file is an asset when its first line names
  /// <c>script_class="QuantumAsset"</c>, and its <c>AssetType</c> and <c>Guid</c> lines of the <c>[resource]</c>
  /// section give the entry. Embedded assets have no file and are never indexed. Type names resolve only through
  /// <see cref="AssetPropertyCodec.TypeTable"/>. The Views, Map entity views and Scenes sections belong to the baker and
  /// are kept. Paths are relative to a project root, <c>res://</c> for the game. Editor main thread.
  /// </summary>
  public static class QuantumAssetIndexBuilder {
    /// <summary>The index file, relative to the project root.</summary>
    public const string IndexFile = "QuantumUser/QuantumAssetIndex.tres";

    /// <summary>The folder of the bake outputs, relative to the project root.</summary>
    public const string BakedFolder = "QuantumUser/Baked/";

    const string ResourceHeader = "[gd_resource ";
    const string AssetScriptClass = " script_class=\"QuantumAsset\"";
    const string ResourceSection = "[resource]";
    const string AssetTypeLine = "AssetType = ";
    const string GuidLine = "Guid = ";

    /// <summary>Every <c>.tres</c> file under <paramref name="directory"/>, as the editor's file system lists it.</summary>
    public static List<string> ListTresFiles(EditorFileSystemDirectory directory) {
      var files = new List<string>();
      AddTresFiles(directory, files);
      return files;
    }

    /// <summary>
    /// Rebuilds the Assets section of the index file under <paramref name="root"/> from <paramref name="files"/> and
    /// keeps its other sections. The file is written only when the Assets section changed (or the file is missing or
    /// unreadable), so a rebuild that changes nothing leaves it byte-identical. Errors are returned, not printed.
    /// </summary>
    public static QuantumAssetIndexBuildResult Rebuild(string root, IReadOnlyList<string> files) {
      var watch = Stopwatch.StartNew();
      var errors = new List<string>();
      var path = root + IndexFile;
      using var index = LoadIndex(path, errors, out var readable);
      var before = (index.AssetGuids, index.AssetPaths, index.AssetFiles, index.AssetTypes);
      BuildAssets(root, files, index, errors);
      var written = false;
      if (!readable || !before.AssetGuids.AsSpan().SequenceEqual(index.AssetGuids) || !before.AssetPaths.AsSpan().SequenceEqual(index.AssetPaths)
        || !before.AssetFiles.AsSpan().SequenceEqual(index.AssetFiles) || !before.AssetTypes.AsSpan().SequenceEqual(index.AssetTypes)) {
        written = SaveIndex(index, path, errors);
      }
      return new QuantumAssetIndexBuildResult(errors, index.AssetGuids.Length, written, watch.Elapsed);
    }

    /// <summary>
    /// Replaces the Assets section of <paramref name="index"/> with the assets among <paramref name="files"/>, sorted by
    /// file path, and adds an error for each file left out: a missing or unknown type, an invalid GUID (zero, or a
    /// reserved type bit set), a GUID an earlier file has (the first file in path order stays), and a file in
    /// <see cref="BakedFolder"/> that no scene record of <paramref name="index"/> claims. A baked file's Quantum path is
    /// its scene's path plus <c>|</c> and the type name. <paramref name="index"/> must be consistent
    /// (<see cref="QuantumAssetIndex.IsConsistent"/>), as <see cref="Rebuild"/> ensures.
    /// </summary>
    public static void BuildAssets(string root, IReadOnlyList<string> files, QuantumAssetIndex index, List<string> errors) {
      var claimed = ClaimedOutputs(index);
      var bakedFolder = root + BakedFolder;
      var firstFiles = new Dictionary<long, string>();
      var guids = new List<long>();
      var paths = new List<string>();
      var assetFiles = new List<string>();
      var types = new List<string>();

      foreach (var file in files.Distinct(StringComparer.Ordinal).OrderBy(f => f, StringComparer.Ordinal)) {
        string typeText, guidText;
        try {
          if (!ReadAssetLines(file, out typeText, out guidText)) {
            continue;
          }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
          errors.Add($"{file}: cannot be read ({e.Message}); the asset is not indexed.");
          continue;
        }

        var valid = true;
        Type type = null;
        if (typeText == null) {
          errors.Add($"{file}: the asset has no AssetType; it is not indexed.");
          valid = false;
        } else if (!TryParseTypeName(typeText, out var typeName) || !AssetPropertyCodec.TypeTable.TryResolve(typeof(AssetObject), typeName, out type)) {
          errors.Add($"{file}: AssetType {Shorten(typeText)} is not a concrete Quantum asset type; the asset is not indexed.");
          valid = false;
        }
        var guid = 0L;
        if (guidText == null || !long.TryParse(guidText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out guid)
          || guid == AssetGuid.Invalid || (guid & AssetGuid.ReservedBits) != 0) {
          errors.Add($"{file}: invalid GUID {Shorten(guidText ?? "0")} (zero, or a reserved type bit set); the asset is not indexed.");
          valid = false;
        }
        if (!valid) {
          continue;
        }

        string quantumPath;
        if (file.StartsWith(bakedFolder, StringComparison.Ordinal)) {
          if (!claimed.TryGetValue(guid, out var scene)) {
            errors.Add($"{file}: a bake output that no scene record claims; bake its scene or delete the file.");
            continue;
          }
          quantumPath = QuantumPath(scene, "res://") + "|" + type.Name;
        } else {
          quantumPath = QuantumPath(file, root);
        }
        if (firstFiles.TryGetValue(guid, out var first)) {
          errors.Add($"{file}: duplicate GUID {guid}, also in {first}; the asset is not indexed.");
          continue;
        }
        firstFiles.Add(guid, file);
        guids.Add(guid);
        paths.Add(quantumPath);
        assetFiles.Add(file);
        types.Add(type.FullName);
      }

      index.AssetGuids = guids.ToArray();
      index.AssetPaths = paths.ToArray();
      index.AssetFiles = assetFiles.ToArray();
      index.AssetTypes = types.ToArray();
    }

    /// <summary>
    /// The Quantum path of a file (DEC-050): <paramref name="path"/> without <paramref name="root"/> and without its
    /// extension. <c>res://QuantumUser/Resources/Foo.tres</c> is <c>QuantumUser/Resources/Foo</c>.
    /// </summary>
    public static string QuantumPath(string path, string root) {
      if (path.StartsWith(root, StringComparison.Ordinal)) {
        path = path.Substring(root.Length);
      }
      var dot = path.LastIndexOf('.');
      return dot > path.LastIndexOf('/') ? path.Substring(0, dot) : path;
    }

    /// <summary>
    /// Reads a <c>.tres</c> file as text. Returns false when its first line does not name
    /// <c>script_class="QuantumAsset"</c>. Otherwise <paramref name="assetType"/> and <paramref name="guid"/> are the
    /// values of the first <c>AssetType</c> and <c>Guid</c> lines of the <c>[resource]</c> section, or null when it has
    /// none. Quoted strings are followed across lines, so the text of a multi-line string never counts as a line.
    /// Reading stops when both lines are found, which Godot writes right after the <c>script</c> line.
    /// </summary>
    static bool ReadAssetLines(string file, out string assetType, out string guid) {
      assetType = null;
      guid = null;
      using var reader = new StreamReader(ProjectSettings.GlobalizePath(file), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
      var header = reader.ReadLine();
      if (header == null || !header.StartsWith(ResourceHeader, StringComparison.Ordinal) || !header.Contains(AssetScriptClass, StringComparison.Ordinal)) {
        return false;
      }
      var inResource = false;
      var inString = false;
      string line;
      while ((line = reader.ReadLine()) != null) {
        if (!inString) {
          if (line.StartsWith('[')) {
            if (inResource) {
              break;
            }
            inResource = line == ResourceSection;
          } else if (inResource) {
            if (assetType == null && line.StartsWith(AssetTypeLine, StringComparison.Ordinal)) {
              assetType = line.Substring(AssetTypeLine.Length);
            } else if (guid == null && line.StartsWith(GuidLine, StringComparison.Ordinal)) {
              guid = line.Substring(GuidLine.Length);
            }
            if (assetType != null && guid != null) {
              break;
            }
          }
        }
        inString = EndsInString(line, inString);
      }
      return true;
    }

    /// <summary>
    /// Whether a line that starts inside a quoted string or not (<paramref name="inString"/>) ends inside one. Outside a
    /// string, <c>;</c> starts a comment to the end of the line, as in Godot's parser, so a quote in a comment opens no
    /// string.
    /// </summary>
    static bool EndsInString(string line, bool inString) {
      for (var i = 0; i < line.Length; ++i) {
        var c = line[i];
        if (!inString) {
          if (c == ';') {
            return false;
          }
          inString = c == '"';
        } else if (c == '\\') {
          ++i; // an escaped character; a backslash at the end of the line escapes the line break
        } else if (c == '"') {
          inString = false;
        }
      }
      return inString;
    }

    /// <summary>A type name is written as a plain quoted string: <c>"Quantum.PhysicsMaterial"</c>.</summary>
    static bool TryParseTypeName(string text, out string name) {
      name = null;
      if (text.Length < 3 || text[0] != '"' || text[^1] != '"') {
        return false;
      }
      name = text.Substring(1, text.Length - 2);
      return name.IndexOfAny(new[] { '"', '\\' }) < 0;
    }

    /// <summary>Text from a file in an error message, cut to a readable length.</summary>
    static string Shorten(string text) {
      const int MaxLength = 120;
      return text.Length <= MaxLength ? text : text.Substring(0, MaxLength) + "…";
    }

    /// <summary>For each output GUID of the scene records, its scene's path; a GUID listed twice keeps its first scene.</summary>
    static Dictionary<long, string> ClaimedOutputs(QuantumAssetIndex index) {
      var claimed = new Dictionary<long, string>();
      var output = 0;
      for (var scene = 0; scene < index.ScenePaths.Length; ++scene) {
        for (var end = output + index.SceneOutputCounts[scene]; output < end; ++output) {
          claimed.TryAdd(index.SceneOutputs[output], index.ScenePaths[scene]);
        }
      }
      return claimed;
    }

    /// <summary>
    /// Loads the index at <paramref name="path"/> into an instance the caller owns and disposes. A missing file gives a
    /// new, empty index; an unreadable or inconsistent one is an error and gives a new index with empty baker sections,
    /// which the next "Bake all scenes" fills again. The file is loaded past Godot's resource cache
    /// (<c>CacheMode.Ignore</c>), so the instance is never shared and its disposal frees it at once: a cached resource
    /// whose C# wrapper the GC collected crashes the editor when it is loaded again before the wrapper's finalizer ran
    /// (Godot defect, <c>docs/known-godot-issues/godot-dotnet-collected-wrapper-reload-crash.md</c>).
    /// </summary>
    internal static QuantumAssetIndex LoadIndex(string path, List<string> errors, out bool readable) {
      readable = false;
      if (!Godot.FileAccess.FileExists(path)) {
        return new QuantumAssetIndex();
      }
      var resource = ResourceLoader.Load(path, "", ResourceLoader.CacheMode.Ignore);
      if (resource is not QuantumAssetIndex index) {
        resource?.Dispose();
        errors.Add($"{path}: not a readable asset index; it is written again with empty baker sections. Bake all scenes to fill them.");
        return new QuantumAssetIndex();
      }
      if (!index.IsConsistent(out var error)) {
        index.Dispose();
        errors.Add($"{path}: {error}; it is written again with empty baker sections. Bake all scenes to fill them.");
        return new QuantumAssetIndex();
      }
      readable = true;
      return index;
    }

    internal static bool SaveIndex(QuantumAssetIndex index, string path, List<string> errors) {
      DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
      var result = ResourceSaver.Save(index, path);
      if (result != Error.Ok) {
        errors.Add($"{path}: cannot be written ({result}).");
        return false;
      }
      return true;
    }

    static void AddTresFiles(EditorFileSystemDirectory directory, List<string> files) {
      for (var i = 0; i < directory.GetFileCount(); ++i) {
        if (directory.GetFile(i).EndsWith(".tres", StringComparison.OrdinalIgnoreCase)) {
          files.Add(directory.GetFilePath(i));
        }
      }
      for (var i = 0; i < directory.GetSubdirCount(); ++i) {
        AddTresFiles(directory.GetSubdir(i), files);
      }
    }
  }
}
#endif
