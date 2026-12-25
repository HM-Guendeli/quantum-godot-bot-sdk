namespace Unity2Godot;

using System.Globalization;
using System.Reflection;
using System.Text;
using Photon.Deterministic;
using Quantum;

/// <summary>
/// Writes a Unity object's YAML as the asset codec's properties (<c>addons/quantum/Runtime/Assets/README.md</c>). The C#
/// type decides how each value is written, with the codec's own field rules (<see cref="SerializedFields"/>), because
/// the YAML does not tell a bool or an enum from an int and the codec rejects a value of another type. A YAML key without a field is an
/// error, so nothing is lost silently; a field without a YAML key keeps its C# default, as in Unity.
/// </summary>
sealed class PropertyWriter {
  static readonly Assembly[] Assemblies = { typeof(HFSMRoot).Assembly, typeof(FP).Assembly, typeof(AssetObject).Assembly };

  /// <summary>The rid that Unity writes for null.</summary>
  const string NullReference = "-2";

  readonly string _source;
  readonly Dictionary<string, YamlMap> _references = new();
  readonly HashSet<string> _usedReferences = new();
  readonly StringBuilder _text = new();

  /// <summary>Set when a value needs the resource format 4 (byte arrays as Base64).</summary>
  public bool NeedsFormat4 { get; private set; }

  public string Text => _text.ToString();

  public PropertyWriter(string source, YamlMap body) {
    _source = source;
    foreach (YamlMap reference in body.Map("references")?.List("RefIds") ?? new List<object>()) {
      if (reference.Text("rid") != NullReference) {
        _references.Add(reference.Text("rid"), reference);
      }
    }
  }

  public static Type FindType(string fullName) {
    return Assemblies.Select(a => a.GetType(fullName)).FirstOrDefault(t => t != null);
  }

  Exception Error(string path, string message) => new InvalidDataException($"{_source}: {path}: {message}");

  public void Line(string name, string value) => _text.Append(name).Append(" = ").Append(value).Append('\n');

  /// <summary>Every reference of the file was written once: the codec stores by value, so a shared one would become copies.</summary>
  public void CheckReferences() {
    foreach (var rid in _references.Keys.Except(_usedReferences)) {
      throw Error("references", $"rid {rid} is not used by any field");
    }
  }

  public void Object(Type type, YamlMap map, string prefix) {
    var used = new HashSet<string>(StringComparer.Ordinal);
    foreach (var field in SerializedFields.Of(type)) {
      if (field.DeclaringType == typeof(AssetObject)) {
        continue;
      }
      var key = FormerNames(field).Prepend(field.Name).FirstOrDefault(map.Has);
      if (key == null) {
        continue;
      }
      used.Add(key);
      Field(field.FieldType, field.IsDefined(typeof(SerializeReference), false), map[key], prefix + field.Name);
    }
    foreach (var key in map.Keys) {
      // Unity's own keys, the asset's identity and the type table are not fields of the type.
      if (!used.Contains(key) && !key.StartsWith("m_", StringComparison.Ordinal)
        && key is not ("Identifier" or "references" or "serializedVersion" or "_empty_prototype_dummy_field_")) {
        throw Error(prefix + key, $"{type.FullName} has no such field");
      }
    }
  }

  static IEnumerable<string> FormerNames(FieldInfo field) {
    return field.GetCustomAttributes(false).Where(a => a.GetType().Name == "FormerlySerializedAsAttribute")
      .Select(a => a.GetType().GetProperty("oldName")?.GetValue(a) as string).Where(n => n != null);
  }

  void Field(Type type, bool polymorphic, object node, string path) {
    var element = type.IsArray ? type.GetElementType()
      : type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>) ? type.GetGenericArguments()[0] : null;
    if (element != null) {
      if (!polymorphic && IsValue(element)) {
        Line(path, Array(element, node, path));
        return;
      }
      var items = node as List<object> ?? (node is "" ? new List<object>() : throw Error(path, "expected a list"));
      Line(path + "/count", items.Count.ToString(CultureInfo.InvariantCulture));
      for (var i = 0; i < items.Count; ++i) {
        Item(element, polymorphic, items[i], $"{path}/{i}");
      }
    } else if (!polymorphic && IsValue(type)) {
      Line(path, Value(type, node, path));
    } else {
      Item(type, polymorphic, node, path);
    }
  }

  void Item(Type type, bool polymorphic, object node, string path) {
    var map = node as YamlMap ?? throw Error(path, "expected an object");
    if (polymorphic) {
      Reference(map.Text("rid") ?? throw Error(path, "expected a rid"), path);
      return;
    }
    if (!type.IsDefined(typeof(SerializableAttribute), false)) {
      throw Error(path, $"{type.FullName} is not serializable");
    }
    Object(type, map, path + "/");
  }

  void Reference(string rid, string path) {
    if (rid == NullReference) {
      Line(path + "/__type", "\"\"");
      return;
    }
    if (!_references.TryGetValue(rid, out var reference)) {
      throw Error(path, $"unknown rid {rid}");
    }
    if (!_usedReferences.Add(rid)) {
      throw Error(path, $"rid {rid} is used twice; the codec stores by value");
    }
    var typeNode = reference.Map("type");
    var name = typeNode.Text("ns") is { Length: > 0 } ns ? ns + "." + typeNode.Text("class") : typeNode.Text("class");
    var type = FindType(name) ?? throw Error(path, $"unknown type {name}");
    Component(type, reference["data"] as YamlMap ?? new YamlMap(), path);
  }

  /// <summary>A polymorphic value: its type, then its fields.</summary>
  public void Component(Type type, YamlMap data, string path) {
    Line(path + "/__type", Quote(type.FullName));
    Object(type, data, path + "/");
  }

  static bool IsValue(Type type) {
    return type == typeof(FP) || type == typeof(AssetGuid) || IsAssetRef(type) || type == typeof(string) || type.IsEnum
      || (type.IsPrimitive && type != typeof(IntPtr) && type != typeof(UIntPtr)) || type == typeof(MapEntityId);
  }

  static bool IsAssetRef(Type type) => type == typeof(AssetRef) || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(AssetRef<>));

  string Value(Type type, object node, string path) {
    if (type == typeof(string)) {
      return Quote(TypeName(node as string ?? throw Error(path, "expected text"), path));
    }
    if (type == typeof(FP)) {
      // A plain number: the field was an int in the Bot SDK that wrote the file (UTMomentumData.Value before 3.10).
      return node is string whole ? (long.Parse(whole, CultureInfo.InvariantCulture) << 16).ToString(CultureInfo.InvariantCulture)
        : Integer(typeof(long), (node as YamlMap)?.Text("RawValue"), path);
    }
    if (type == typeof(AssetGuid)) {
      return Integer(typeof(long), (node as YamlMap)?.Text("Value"), path);
    }
    if (IsAssetRef(type)) {
      return Integer(typeof(long), (node as YamlMap)?.Map("Id")?.Text("Value"), path);
    }
    var text = node as string;
    if (type == typeof(bool)) {
      return text switch { "0" => "false", "1" => "true", _ => throw Error(path, $"'{text}' is not a bool") };
    }
    if (type == typeof(float) || type == typeof(double)) {
      if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) {
        throw Error(path, $"'{text}' is not a number");
      }
      var result = number.ToString("R", CultureInfo.InvariantCulture);
      return result.Contains('.') || result.Contains('E') ? result : result + ".0";
    }
    if (type == typeof(MapEntityId)) {
      throw Error(path, "entity references are not converted");
    }
    return Integer(type.IsEnum ? type.GetEnumUnderlyingType() : type, text, path);
  }

  /// <summary>An integer, checked against the range of its type.</summary>
  string Integer(Type type, string text, string path) {
    try {
      return Convert.ToString(Convert.ChangeType(text ?? throw Error(path, "expected a number"), type, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    } catch (Exception e) when (e is FormatException or OverflowException) {
      throw Error(path, $"'{text}' is not a {type.Name}");
    }
  }

  /// <summary>Unity writes a system type with version, culture and key; this project uses "Type, Assembly".</summary>
  string TypeName(string text, string path) {
    if (!path.EndsWith("/AssemblyQualifiedName", StringComparison.Ordinal) || text.Length == 0) {
      return text;
    }
    var parts = text.Split(',', StringSplitOptions.TrimEntries);
    if (FindType(parts[0]) == null) {
      throw Error(path, $"unknown type {parts[0]}");
    }
    return $"{parts[0]}, {parts[1]}";
  }

  string Array(Type element, object node, string path) {
    var items = node as List<object>;
    if (items == null) {   // Unity writes arrays of integers as little-endian hex
      if (node is not string hex || !element.IsPrimitive) {
        throw Error(path, "expected a list");
      }
      var bytes = Convert.FromHexString(hex);
      if (element == typeof(byte)) {
        NeedsFormat4 = true;
        return bytes.Length == 0 ? "PackedByteArray()" : $"PackedByteArray(\"{Convert.ToBase64String(bytes)}\")";
      }
      items = new List<object>();
      if (element == typeof(int)) {
        for (var i = 0; i < bytes.Length; i += 4) {
          items.Add(BitConverter.ToInt32(bytes, i).ToString(CultureInfo.InvariantCulture));
        }
      } else if (bytes.Length > 0) {
        throw Error(path, $"hex arrays of {element.Name} are not converted");
      }
    }
    var type = element.IsEnum ? element.GetEnumUnderlyingType() : element;
    var packed = type == typeof(string) ? "PackedStringArray"
      : type == typeof(float) ? "PackedFloat32Array"
      : type == typeof(double) ? "PackedFloat64Array"
      : type == typeof(bool) || type == typeof(byte) ? "PackedByteArray"
      : type == typeof(int) || type == typeof(short) || type == typeof(ushort) || type == typeof(sbyte) || type == typeof(char) ? "PackedInt32Array"
      : "PackedInt64Array";
    if (packed == "PackedByteArray" && items.Count > 0) {
      throw Error(path, $"lists of {element.Name} are not converted");
    }
    return $"{packed}({string.Join(", ", items.Select((item, i) => Value(element, item, $"{path}/{i}")))})";
  }

  public static string Quote(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
