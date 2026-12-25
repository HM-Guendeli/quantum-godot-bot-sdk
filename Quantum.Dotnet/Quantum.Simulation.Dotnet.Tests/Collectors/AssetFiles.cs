namespace Quantum.Tests {
  using System;
  using System.Collections;
  using System.Collections.Generic;
  using System.Globalization;
  using System.IO;
  using System.Linq;
  using System.Reflection;
  using System.Runtime.CompilerServices;
  using System.Text;
  using System.Text.RegularExpressions;
  using Photon.Deterministic;

  /// <summary>
  /// Builds Quantum assets from the project's <c>.tres</c> files without Godot, for simulation tests of the real configs.
  /// It reads the text the asset codec writes (<c>addons/quantum/Runtime/Assets/README.md</c>), without dictionaries and
  /// with empty entity references only, and throws on anything it does not know.
  /// </summary>
  public static class AssetFiles {
    internal sealed class Node {
      public string Value;
      public readonly Dictionary<string, Node> Children = new(StringComparer.Ordinal);
    }

    static readonly Assembly[] Assemblies = { typeof(HFSMRoot).Assembly, typeof(AssetObject).Assembly, typeof(FP).Assembly };

    public static readonly string ProjectFolder = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile()), "../../.."));

    static string ThisFile([CallerFilePath] string path = "") => path;

    /// <summary>New objects of every asset in the project's asset index.</summary>
    public static AssetObject[] LoadAll() {
      var index = File.ReadAllText(Path.Combine(ProjectFolder, "QuantumUser/QuantumAssetIndex.tres"));
      var files = Regex.Match(index, @"^AssetFiles = PackedStringArray\((.*)\)", RegexOptions.Multiline).Groups[1].Value;
      return Regex.Matches(files, @"""res://([^""]*)""").Select(m => Load(Path.Combine(ProjectFolder, m.Groups[1].Value))).ToArray();
    }

    public static AssetObject Load(string file) {
      try {
        var root = Parse(File.ReadAllText(file));
        var asset = (AssetObject)Activator.CreateInstance(FindType(Text(root.Children["AssetType"].Value)));
        asset.Guid = new AssetGuid(Integer(root.Children["Guid"].Value));
        root.Children.Remove("AssetType");
        root.Children.Remove("Guid");
        root.Children.Remove("script");
        root.Children.Remove("metadata");
        Fill(asset, root);
        return asset;
      } catch (Exception e) {
        throw new InvalidDataException($"{file}: {e.Message}", e);
      }
    }

    internal static Node Parse(string text) {
      var root = new Node();
      var at = text.IndexOf("[resource]", StringComparison.Ordinal) + "[resource]".Length;
      while (true) {
        while (at < text.Length && char.IsWhiteSpace(text[at])) {
          ++at;
        }
        if (at >= text.Length) {
          return root;
        }
        var equals = text.IndexOf(" = ", at, StringComparison.Ordinal);
        var node = root;
        foreach (var token in text[at..equals].Split('/')) {
          if (!node.Children.TryGetValue(token, out var child)) {
            node.Children.Add(token, child = new Node());
          }
          node = child;
        }
        // The value ends at the first line end outside a string.
        var start = at = equals + 3;
        for (var quoted = false; at < text.Length && (quoted || text[at] != '\n'); ++at) {
          if (text[at] == '\\') {
            ++at;
          } else if (text[at] == '"') {
            quoted = !quoted;
          }
        }
        node.Value = text[start..at];
      }
    }

    internal static Type FindType(string name) {
      return Assemblies.Select(a => a.GetType(name)).FirstOrDefault(t => t != null) ?? throw new InvalidDataException($"unknown type {name}");
    }

    internal static void Fill(object target, Node node) {
      var fields = SerializedFields.Of(target.GetType()).ToDictionary(f => f.Name);
      foreach (var (name, child) in node.Children) {
        if (name == "__type") {
          continue;
        }
        if (!fields.TryGetValue(name, out var field)) {
          throw new InvalidDataException($"{target.GetType().FullName} has no field {name}");
        }
        field.SetValue(target, Read(field.FieldType, child, field.GetValue(target)));
      }
    }

    static object Read(Type type, Node node, object current) {
      if (type.IsArray) {
        return ReadArray(type.GetElementType(), node);
      }
      if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>)) {
        return Activator.CreateInstance(type, ReadArray(type.GetGenericArguments()[0], node));
      }
      if (node.Value != null) {
        return Value(type, node.Value);
      }
      if (node.Children.TryGetValue("__type", out var typeName)) {
        var name = Text(typeName.Value);
        if (name.Length == 0) {
          return null;
        }
        type = FindType(name);
        current = null;
      }
      var result = current ?? Activator.CreateInstance(type);
      Fill(result, node);
      return result;
    }

    static Array ReadArray(Type element, Node node) {
      if (node.Value == null) {
        var items = Array.CreateInstance(element, (int)Integer(node.Children["count"].Value));
        for (var i = 0; i < items.Length; ++i) {
          // An element without properties has no line of its own.
          items.SetValue(node.Children.TryGetValue(i.ToString(CultureInfo.InvariantCulture), out var item) ? Read(element, item, null) : Activator.CreateInstance(element), i);
        }
        return items;
      }
      var open = node.Value.IndexOf('(');
      var content = node.Value[(open + 1)..^1];
      if (node.Value.StartsWith("PackedByteArray", StringComparison.Ordinal) && element == typeof(byte) && (content.Length == 0 || content[0] == '"')) {
        return content.Length == 0 ? Array.Empty<byte>() : Convert.FromBase64String(Text(content));
      }
      var values = content.Length == 0 ? new List<string>()
        : element == typeof(string) ? Regex.Matches(content, @"""(?:[^""\\]|\\.)*""", RegexOptions.Singleline).Select(m => m.Value).ToList()
        : content.Split(',', StringSplitOptions.TrimEntries).ToList();
      var array = Array.CreateInstance(element, values.Count);
      for (var i = 0; i < values.Count; ++i) {
        array.SetValue(Value(element, values[i]), i);
      }
      return array;
    }

    static object Value(Type type, string text) {
      if (type == typeof(string)) {
        return Text(text);
      }
      if (type == typeof(bool)) {
        return text switch { "true" or "1" => true, "false" or "0" => false, _ => throw new InvalidDataException($"'{text}' is not a bool") };
      }
      if (type == typeof(float)) {
        return float.Parse(text, CultureInfo.InvariantCulture);
      }
      if (type == typeof(double)) {
        return double.Parse(text, CultureInfo.InvariantCulture);
      }
      if (type == typeof(ulong) || (type.IsEnum && type.GetEnumUnderlyingType() == typeof(ulong))) {
        throw new InvalidDataException($"{type.Name} is not supported");
      }
      var number = Integer(text);
      if (type == typeof(FP)) {
        return FP.FromRaw(number);
      }
      if (type == typeof(MapEntityId)) {
        return number == 0 ? default(MapEntityId) : throw new InvalidDataException("entity references are not supported");
      }
      if (type == typeof(AssetGuid)) {
        return new AssetGuid(number);
      }
      if (type == typeof(AssetRef) || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(AssetRef<>))) {
        var reference = Activator.CreateInstance(type);
        type.GetField("Id").SetValue(reference, new AssetGuid(number));
        return reference;
      }
      return type.IsEnum ? Enum.ToObject(type, number) : Convert.ChangeType(number, type, CultureInfo.InvariantCulture);
    }

    static long Integer(string text) => long.Parse(text, CultureInfo.InvariantCulture);

    internal static string Text(string quoted) {
      var result = new StringBuilder();
      for (var i = 1; i < quoted.Length - 1; ++i) {
        result.Append(quoted[i] == '\\' ? quoted[++i] switch { 'n' => '\n', 't' => '\t', var c => c } : quoted[i]);
      }
      return result.ToString();
    }
  }
}
