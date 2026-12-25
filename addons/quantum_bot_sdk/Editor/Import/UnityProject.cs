#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Globalization;
  using System.IO;
  using System.Linq;
  using System.Text.RegularExpressions;

  /// <summary>
  /// What a document import needs to know about the Unity project the document is in: which Quantum asset a Unity GUID
  /// means, and which GUIDs Unity's compiler gave to the document's assets. Reads files only.
  /// </summary>
  public sealed class UnityProject {
    /// <summary>The file id of the prototype in every <c>.qprototype</c>, part of the GUID Quantum derives for it.</summary>
    const long PrototypeFileId = 3097001405596171208;

    /// <summary>The GUIDs of the assets Unity compiled from a document, by circuit id, and of the main assets by name.</summary>
    public sealed record CompiledGuids(Dictionary<string, long> ByCircuitId, Dictionary<string, long> ByName);

    readonly string _assets;
    Dictionary<string, string> _filesByGuid;

    /// <param name="assets">The project's <c>Assets</c> folder.</param>
    public UnityProject(string assets) {
      _assets = Path.GetFullPath(assets);
    }

    /// <summary>The project a file is in, or null when no folder above it is called <c>Assets</c>.</summary>
    public static UnityProject Around(string file) {
      for (var folder = Path.GetDirectoryName(Path.GetFullPath(file)); folder != null; folder = Path.GetDirectoryName(folder)) {
        if (Path.GetFileName(folder) == "Assets") {
          return new UnityProject(folder);
        }
      }
      return null;
    }

    /// <summary>The file with a Unity GUID, or null.</summary>
    public string FindFile(string unityGuid) {
      if (_filesByGuid == null) {
        _filesByGuid = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var meta in Directory.EnumerateFiles(_assets, "*.meta", SearchOption.AllDirectories)) {
          var guid = Regex.Match(File.ReadAllText(meta), @"^guid: (\w{32})", RegexOptions.Multiline);
          if (guid.Success) {
            _filesByGuid[guid.Groups[1].Value] = meta[..^".meta".Length];
          }
        }
      }
      return _filesByGuid.GetValueOrDefault(unityGuid);
    }

    /// <summary>The Quantum GUID of the main asset of a file, given the Unity GUID of the file. 0 when it has none.</summary>
    public long QuantumGuid(string unityGuid) {
      var file = FindFile(unityGuid);
      switch (Path.GetExtension(file)) {
        case ".qprototype":
          return DeriveGuid(unityGuid, PrototypeFileId);
        case ".asset" when File.Exists(file):
          // Unity numbers the main object of an asset file 11400000.
          var main = Objects(file).FirstOrDefault(o => o.StartsWith("--- !u!114 &11400000", StringComparison.Ordinal));
          return main == null ? 0 : Guid(main);
        default:
          return 0;
      }
    }

    /// <summary>The GUID Quantum for Unity derives from a file's GUID and an object's file id.</summary>
    public static long DeriveGuid(string unityGuid, long fileId) {
      var hash = (ulong)fileId;
      for (var part = 0; part < 4; ++part) {
        // Unity writes the lowest hex digit of each of its four numbers first.
        var digits = unityGuid.Substring(part * 8, 8).Reverse().ToArray();
        hash = unchecked(hash * 397) ^ uint.Parse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
      }
      return (long)hash & long.MaxValue & ~AssetGuid.ReservedBits;
    }

    /// <summary>The GUIDs in the compiled assets of the document called <paramref name="name"/>.</summary>
    public CompiledGuids ReadCompiledGuids(string name) {
      var result = new CompiledGuids(new Dictionary<string, long>(), new Dictionary<string, long>());
      foreach (var suffix in new[] { "", "Blackboard", "BlackboardInitializer", "_DefaultConfig" }) {
        foreach (var file in Directory.EnumerateFiles(_assets, name + suffix + ".asset", SearchOption.AllDirectories)) {
          foreach (var item in Objects(file)) {
            var guid = Guid(item);
            if (guid == 0) {
              continue;
            }
            var circuitId = Regex.Match(item, @"^  CircuitId: (\S+)", RegexOptions.Multiline);
            if (circuitId.Success) {
              result.ByCircuitId[circuitId.Groups[1].Value] = guid;
            } else if (item.StartsWith("--- !u!114 &11400000", StringComparison.Ordinal)) {
              result.ByName[name + suffix] = guid;
            }
          }
        }
      }
      return result;
    }

    static IEnumerable<string> Objects(string file) {
      return Regex.Split(File.ReadAllText(file).Replace("\r\n", "\n"), @"^(?=--- )", RegexOptions.Multiline);
    }

    static long Guid(string item) {
      var guid = Regex.Match(item, @"^  Identifier:\n(?:    .*\n)*?    Guid:\n      Value: (-?\d+)", RegexOptions.Multiline);
      return guid.Success ? long.Parse(guid.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
    }
  }
}
#endif
