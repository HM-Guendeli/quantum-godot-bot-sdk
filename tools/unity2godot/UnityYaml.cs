namespace Unity2Godot;

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>A mapping in file order. Values are <c>string</c>, <see cref="YamlMap"/> or <c>List&lt;object&gt;</c>.</summary>
sealed class YamlMap {
  readonly List<string> _keys = new();
  readonly Dictionary<string, object> _values = new(StringComparer.Ordinal);

  public IReadOnlyList<string> Keys => _keys;

  public object this[string key] {
    get => _values.TryGetValue(key, out var value) ? value : null;
    set {
      if (!_values.ContainsKey(key)) {
        _keys.Add(key);
      }
      _values[key] = value;
    }
  }

  public bool Has(string key) => _values.ContainsKey(key);
  public YamlMap Map(string key) => this[key] as YamlMap;
  public List<object> List(string key) => this[key] as List<object>;
  public string Text(string key) => this[key] as string;
}

/// <summary>One <c>--- !u!114 &amp;id</c> document of a Unity file.</summary>
sealed class UnityDocument {
  public int ClassId;
  public string FileId;
  public bool Stripped;
  public string TypeName;
  public YamlMap Body;

  /// <summary>The C# type of a MonoBehaviour or ScriptableObject, without its assembly: "Quantum.SystemsConfig".</summary>
  public string ScriptType {
    get {
      var id = Body.Text("m_EditorClassIdentifier") ?? "";
      var separator = id.IndexOf("::", StringComparison.Ordinal);
      return separator < 0 ? id : id[(separator + 2)..];
    }
  }
}

/// <summary>
/// Reads the subset of YAML that Unity writes: block maps and lists, flow maps and lists, and plain, single and double
/// quoted scalars that wrap over lines. Anything else throws, so a misread file cannot pass silently.
/// </summary>
sealed class UnityYaml {
  static readonly Regex Header = new(@"^--- !u!(\d+) &(-?\d+)( stripped)?$");
  static readonly Regex Key = new(@"^((?:'[^':]*')|(?:[^\s:'""{\[][^:]*)):(?: (.*))?$");

  readonly string _path;
  readonly string[] _lines;
  int _at;

  UnityYaml(string path, string[] lines) {
    _path = path;
    _lines = lines;
  }

  public static List<UnityDocument> Load(string path) {
    var lines = File.ReadAllText(path).Replace("\r\n", "\n").Split('\n');
    var documents = new List<UnityDocument>();
    for (var i = 0; i < lines.Length;) {
      var header = Header.Match(lines[i]);
      if (!header.Success) {
        ++i;
        continue;
      }
      var end = i + 1;
      while (end < lines.Length && !lines[end].StartsWith("--- ", StringComparison.Ordinal)) {
        ++end;
      }
      var root = (YamlMap)new UnityYaml(path, lines[(i + 1)..end]).Block(0);
      documents.Add(new UnityDocument {
        ClassId = int.Parse(header.Groups[1].Value, CultureInfo.InvariantCulture),
        FileId = header.Groups[2].Value,
        Stripped = header.Groups[3].Success,
        TypeName = root.Keys[0],
        Body = root.Map(root.Keys[0]) ?? new YamlMap(),
      });
      i = end;
    }
    return documents;
  }

  Exception Error(string message) => new InvalidDataException($"{_path}: {message} near '{(_at < _lines.Length ? _lines[_at] : "the end")}'");

  static int Indent(string line) {
    var i = 0;
    while (i < line.Length && line[i] == ' ') {
      ++i;
    }
    return i;
  }

  static bool IsItem(string line, int indent) => line.Length > indent && line[indent] == '-' && (line.Length == indent + 1 || line[indent + 1] == ' ');

  void SkipBlank() {
    while (_at < _lines.Length && _lines[_at].Trim().Length == 0) {
      ++_at;
    }
  }

  object Block(int indent) {
    SkipBlank();
    if (_at >= _lines.Length || Indent(_lines[_at]) != indent) {
      throw Error($"expected a block indented by {indent}");
    }
    return IsItem(_lines[_at], indent) ? Items(indent) : Entries(indent);
  }

  List<object> Items(int indent) {
    var items = new List<object>();
    for (SkipBlank(); _at < _lines.Length && Indent(_lines[_at]) == indent && IsItem(_lines[_at], indent); SkipBlank()) {
      var line = _lines[_at];
      var text = line.Length > indent + 2 ? line[(indent + 2)..] : "";
      if (Key.IsMatch(text)) {
        _lines[_at] = new string(' ', indent + 2) + text;   // the item's map, one level deeper
        items.Add(Entries(indent + 2));
      } else {
        items.Add(Scalar(text, indent));
      }
    }
    return items;
  }

  YamlMap Entries(int indent) {
    var map = new YamlMap();
    for (SkipBlank(); _at < _lines.Length && Indent(_lines[_at]) == indent && !IsItem(_lines[_at], indent); SkipBlank()) {
      var match = Key.Match(_lines[_at][indent..]);
      if (!match.Success) {
        throw Error("expected 'key: value'");
      }
      var key = match.Groups[1].Value.Trim('\'');
      var rest = match.Groups[2].Value;
      if (map.Has(key)) {
        throw Error($"duplicate key '{key}'");
      }
      if (rest.Trim().Length > 0) {
        map[key] = Scalar(rest, indent);
        continue;
      }
      ++_at;
      SkipBlank();
      var next = _at < _lines.Length ? Indent(_lines[_at]) : -1;
      map[key] = next > indent || (next == indent && IsItem(_lines[_at], indent)) ? Block(next) : "";
    }
    if (_at < _lines.Length && Indent(_lines[_at]) > indent) {
      throw Error("unexpected indentation");
    }
    return map;
  }

  /// <summary>A value that starts with <paramref name="text"/> on the current line and may continue on deeper lines.</summary>
  object Scalar(string text, int indent) {
    ++_at;
    var first = text.Length > 0 ? text[0] : ' ';
    if (first is '{' or '[') {
      while (Unclosed(text)) {
        text += " " + NextLine().Trim();
      }
      var at = 0;
      return Flow(text, ref at);
    }
    if (first is '"' or '\'') {
      return Quoted(text, first);
    }
    var plain = new StringBuilder(text.Trim());
    var breaks = 0;
    while (_at < _lines.Length) {
      var line = _lines[_at];
      if (line.Trim().Length == 0) {
        ++breaks;
        ++_at;
        continue;
      }
      if (Indent(line) <= indent) {
        break;
      }
      Fold(plain, breaks).Append(line.Trim());
      breaks = 0;
      ++_at;
    }
    return plain.ToString();
  }

  string NextLine() => _at < _lines.Length ? _lines[_at++] : throw Error("unterminated value");

  static StringBuilder Fold(StringBuilder text, int breaks) => breaks == 0 ? text.Append(' ') : text.Append('\n', breaks);

  static bool Unclosed(string text) => text.Count(c => c is '{' or '[') > text.Count(c => c is '}' or ']');

  string Quoted(string line, char quote) {
    var result = new StringBuilder();
    var i = 1;
    while (true) {
      var trailing = 0;   // unescaped spaces at the end of a wrapped line are not content
      var joined = false;
      for (; i < line.Length; ++i) {
        var c = line[i];
        if (c == quote) {
          if (quote == '\'' && i + 1 < line.Length && line[i + 1] == '\'') {
            result.Append('\'');
            ++i;
            trailing = 0;
            continue;
          }
          if (line[(i + 1)..].Trim().Length > 0) {
            throw Error("text after a quoted value");
          }
          return result.ToString();
        }
        if (c == '\\' && quote == '"') {
          if (i + 1 == line.Length) {
            joined = true;
            break;
          }
          Escape(line, ref i, result);
          trailing = 0;
          continue;
        }
        result.Append(c);
        trailing = c == ' ' ? trailing + 1 : 0;
      }
      if (!joined) {
        result.Length -= trailing;
      }
      var breaks = 0;
      for (line = NextLine(); line.Trim().Length == 0; line = NextLine()) {
        ++breaks;
      }
      if (!joined) {
        Fold(result, breaks);
      }
      i = Indent(line);
    }
  }

  void Escape(string line, ref int i, StringBuilder result) {
    var c = line[++i];
    var digits = c switch { 'x' => 2, 'u' => 4, 'U' => 8, _ => 0 };
    if (digits > 0) {
      result.Append(char.ConvertFromUtf32(int.Parse(line.AsSpan(i + 1, digits), NumberStyles.HexNumber, CultureInfo.InvariantCulture)));
      i += digits;
      return;
    }
    result.Append(c switch {
      'n' => '\n', 't' => '\t', 'r' => '\r', '0' => '\0', '"' => '"', '\\' => '\\', '/' => '/', ' ' => ' ', '_' => '\u00a0', 'e' => '\u001b',
      _ => throw Error($"unknown escape '\\{c}'"),
    });
  }

  object Flow(string text, ref int at) {
    Spaces(text, ref at);
    if (text[at] == '{') {
      var map = new YamlMap();
      for (++at; ; ++at) {
        Spaces(text, ref at);
        if (text[at] == '}') {
          ++at;
          return map;
        }
        var colon = text.IndexOf(':', at);
        var key = text[at..colon].Trim();
        at = colon + 1;
        map[key] = Flow(text, ref at);
        Spaces(text, ref at);
        if (text[at] == '}') {
          ++at;
          return map;
        }
        if (text[at] != ',') {
          throw Error("malformed flow map");
        }
      }
    }
    if (text[at] == '[') {
      var list = new List<object>();
      for (++at; ; ++at) {
        Spaces(text, ref at);
        if (text[at] == ']') {
          ++at;
          return list;
        }
        list.Add(Flow(text, ref at));
        Spaces(text, ref at);
        if (text[at] == ']') {
          ++at;
          return list;
        }
        if (text[at] != ',') {
          throw Error("malformed flow list");
        }
      }
    }
    var start = at;
    while (at < text.Length && text[at] is not (',' or '}' or ']')) {
      ++at;
    }
    return text[start..at].Trim();
  }

  static void Spaces(string text, ref int at) {
    while (at < text.Length && text[at] == ' ') {
      ++at;
    }
  }
}
