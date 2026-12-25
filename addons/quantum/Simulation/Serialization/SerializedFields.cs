namespace Quantum {
  using System;
  using System.Collections.Generic;
  using System.Reflection;

  /// <summary>
  /// Unity's field rules: which fields of a type are serialized. A field counts when it is an instance field that is
  /// public or marked <see cref="SerializeField"/> or <see cref="SerializeReference"/>, and that is neither readonly nor
  /// <see cref="NonSerializedAttribute"/>. Properties never count. The JSON asset serializer and the <c>.tres</c> asset
  /// codec both use it, so both see the same fields.
  /// </summary>
  public static class SerializedFields {

    /// <summary>
    /// Returns the serialized fields of <paramref name="type"/>: base class fields first, then each class's fields in
    /// declaration order.
    /// </summary>
    /// <exception cref="InvalidOperationException">Two serialized fields of the hierarchy have the same name, which
    /// Unity rejects as well.</exception>
    public static FieldInfo[] Of(Type type) {
      if (type == null) {
        throw new ArgumentNullException(nameof(type));
      }

      var hierarchy = new List<Type>();
      for (var t = type; t != null; t = t.BaseType) {
        hierarchy.Add(t);
      }

      var result = new List<FieldInfo>();
      var names = new HashSet<string>(StringComparer.Ordinal);
      for (var i = hierarchy.Count - 1; i >= 0; --i) {
        var fields = hierarchy[i].GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        foreach (var field in fields) {
          if (!IsSerialized(field)) {
            continue;
          }
          if (!names.Add(field.Name)) {
            throw new InvalidOperationException($"The field name '{field.Name}' is serialized more than once in {type.FullName} or its base classes.");
          }
          result.Add(field);
        }
      }

      return result.ToArray();
    }

    /// <summary>
    /// Whether <paramref name="field"/> is serialized by Unity's rules.
    /// </summary>
    public static bool IsSerialized(FieldInfo field) {
      if (field == null) {
        throw new ArgumentNullException(nameof(field));
      }

      if (field.IsStatic || field.IsInitOnly || field.IsLiteral || field.IsDefined(typeof(NonSerializedAttribute), false)) {
        return false;
      }

      return field.IsPublic || field.IsDefined(typeof(SerializeField), false) || field.IsDefined(typeof(SerializeReference), false);
    }
  }
}
