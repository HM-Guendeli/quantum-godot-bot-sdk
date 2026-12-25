#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;

  /// <summary>Brings the values of an <see cref="AIConfig"/> in line with those of its default config.</summary>
  public static class BotConfigValues {
    /// <summary>
    /// The own values as far as the default config has them with the same type, and its values for the rest, sorted by name.
    /// </summary>
    public static List<AIConfig.KeyValuePair> Update(IEnumerable<AIConfig.KeyValuePair> own, IEnumerable<AIConfig.KeyValuePair> defaults) {
      var values = own.ToList();
      return defaults.Select(d => Copy(values.FirstOrDefault(v => v.Key == d.Key && v.Type == d.Type) ?? d)).OrderBy(v => v.Key, StringComparer.Ordinal).ToList();
    }

    public static List<AIConfig.KeyValuePair> Reset(IEnumerable<AIConfig.KeyValuePair> defaults) => defaults.Select(Copy).ToList();

    static AIConfig.KeyValuePair Copy(AIConfig.KeyValuePair pair) => new() { Key = pair.Key, Type = pair.Type, Value = pair.Value };

    /// <summary>The field of <see cref="AIConfig.Value"/> that holds a value of a type, or null.</summary>
    public static string FieldOf(AIConfig.EValueType type) => type switch {
      AIConfig.EValueType.None or AIConfig.EValueType.EntityRef => null,
      AIConfig.EValueType.Int => nameof(AIConfig.Value.Integer),
      AIConfig.EValueType.Bool => nameof(AIConfig.Value.Boolean),
      _ => type.ToString(),
    };
  }
}
#endif
