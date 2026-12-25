namespace Quantum.Tests {
  using System;
  using System.Collections;
  using System.Collections.Generic;
  using System.Linq;
  using Photon.Deterministic;

  /// <summary>Lists the differences of two assets, field by field, with references as GUIDs and no null strings or lists.</summary>
  public static class AssetComparer {
    public static List<string> Compare(AssetObject expected, AssetObject actual) {
      var differences = new List<string>();
      if (expected.Guid != actual.Guid) {
        differences.Add($"Guid: expected {expected.Guid.Value}, got {actual.Guid.Value}");
      }
      Compare(expected, actual, "", differences);
      return differences;
    }

    static void Compare(object expected, object actual, string path, List<string> differences) {
      if (Normal(expected) is var a && Normal(actual) is var b && a is string or null && b is string or null) {
        if (!Equals(a, b)) {
          differences.Add($"{path}: expected '{a}', got '{b}'");
        }
      } else if (expected is IList || actual is IList) {
        var (left, right) = (Items(expected), Items(actual));
        if (left.Length != right.Length) {
          differences.Add($"{path}: expected {left.Length} items, got {right.Length}");
          return;
        }
        for (var i = 0; i < left.Length; ++i) {
          Compare(left[i], right[i], $"{path}[{i}]", differences);
        }
      } else if (expected == null || actual == null || expected.GetType() != actual.GetType()) {
        differences.Add($"{path}: expected {expected?.GetType().Name ?? "null"}, got {actual?.GetType().Name ?? "null"}");
      } else {
        foreach (var field in SerializedFields.Of(expected.GetType()).Where(f => f.DeclaringType != typeof(AssetObject))) {
          Compare(field.GetValue(expected), field.GetValue(actual), path.Length == 0 ? field.Name : $"{path}.{field.Name}", differences);
        }
      }
    }

    static object[] Items(object list) => ((IList)list)?.Cast<object>().ToArray() ?? Array.Empty<object>();

    /// <summary>A plain value as text, an empty text as null, anything else unchanged.</summary>
    static object Normal(object value) => value switch {
      null or "" => null,
      string text => text,
      FP number => number.RawValue.ToString(),
      AssetGuid guid => guid.Value.ToString(),
      IList => value,
      _ => value.GetType().IsPrimitive || value.GetType().IsEnum ? value.ToString() : value,
    };
  }
}
