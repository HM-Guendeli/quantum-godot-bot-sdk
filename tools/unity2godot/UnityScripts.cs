namespace Unity2Godot;

using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Quantum;

/// <summary>
/// Finds the C# class of a Unity asset from its <c>m_Script</c>: a script file of the sample by the GUID in its
/// <c>.meta</c>, a class in a precompiled assembly by the file ID Unity derives from the class name.
/// </summary>
sealed class UnityScripts {
  const string ScriptFileId = "11500000";
  static readonly Regex MetaGuid = new(@"^guid: ([0-9a-f]{32})", RegexOptions.Multiline);

  readonly Dictionary<string, string> _scripts = new(StringComparer.Ordinal);
  readonly Dictionary<string, Type> _precompiled = new(StringComparer.Ordinal);

  public UnityScripts(string assetsFolder) {
    foreach (var meta in Directory.EnumerateFiles(assetsFolder, "*.cs.meta", SearchOption.AllDirectories)) {
      _scripts[MetaGuid.Match(File.ReadAllText(meta)).Groups[1].Value] = Path.GetFileNameWithoutExtension(meta[..^".meta".Length]);
    }
    foreach (var type in new[] { typeof(HFSMRoot).Assembly, typeof(AssetObject).Assembly }.SelectMany(a => a.GetTypes())) {
      if (typeof(AssetObject).IsAssignableFrom(type) && !type.IsGenericType) {
        _precompiled.Add(FileId(type.Namespace, type.Name), type);
      }
    }
    _precompiled.Add(FileId("Quantum", "AIConfigBase"), typeof(AIConfig));   // its name up to Bot SDK 3.9
  }

  public Type Find(YamlMap script) {
    var id = script.Text("fileID");
    if (id != ScriptFileId) {
      return _precompiled.TryGetValue(id, out var type) ? type : throw new InvalidDataException($"no asset class has the file ID {id}");
    }
    var guid = script.Text("guid");
    if (!_scripts.TryGetValue(guid, out var name)) {
      throw new InvalidDataException($"no script has the GUID {guid}");
    }
    return PropertyWriter.FindType("Quantum." + name) ?? throw new InvalidDataException($"unknown class Quantum.{name}");
  }

  /// <summary>The first four bytes of MD4("s\0\0\0" + namespace + name), as Unity numbers the classes of an assembly.</summary>
  static string FileId(string space, string name) {
    return BinaryPrimitives.ReadInt32LittleEndian(Md4(Encoding.UTF8.GetBytes("s\0\0\0" + space + name))).ToString();
  }

  static byte[] Md4(byte[] text) {
    var data = new byte[(text.Length + 8) / 64 * 64 + 64];
    text.CopyTo(data, 0);
    data[text.Length] = 0x80;
    BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(data.Length - 8), text.Length * 8L);
    uint a = 0x67452301, b = 0xefcdab89, c = 0x98badcfe, d = 0x10325476;
    var x = new uint[16];
    for (var block = 0; block < data.Length; block += 64) {
      for (var i = 0; i < 16; ++i) {
        x[i] = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(block + i * 4));
      }
      var (aa, bb, cc, dd) = (a, b, c, d);
      Round(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 }, new[] { 3, 7, 11, 19 }, 0, (p, q, r) => (p & q) | (~p & r));
      Round(new[] { 0, 4, 8, 12, 1, 5, 9, 13, 2, 6, 10, 14, 3, 7, 11, 15 }, new[] { 3, 5, 9, 13 }, 0x5a827999, (p, q, r) => (p & q) | (p & r) | (q & r));
      Round(new[] { 0, 8, 4, 12, 2, 10, 6, 14, 1, 9, 5, 13, 3, 11, 7, 15 }, new[] { 3, 9, 11, 15 }, 0x6ed9eba1, (p, q, r) => p ^ q ^ r);
      (a, b, c, d) = (a + aa, b + bb, c + cc, d + dd);
    }
    var hash = new byte[16];
    BinaryPrimitives.WriteUInt32LittleEndian(hash, a);
    BinaryPrimitives.WriteUInt32LittleEndian(hash.AsSpan(4), b);
    BinaryPrimitives.WriteUInt32LittleEndian(hash.AsSpan(8), c);
    BinaryPrimitives.WriteUInt32LittleEndian(hash.AsSpan(12), d);
    return hash;

    void Round(int[] order, int[] shifts, uint constant, Func<uint, uint, uint, uint> mix) {
      for (var i = 0; i < 16; ++i) {
        var next = BitOperations.RotateLeft(a + mix(b, c, d) + x[order[i]] + constant, shifts[i % 4]);
        (a, d, c, b) = (d, c, b, next);
      }
    }
  }
}
