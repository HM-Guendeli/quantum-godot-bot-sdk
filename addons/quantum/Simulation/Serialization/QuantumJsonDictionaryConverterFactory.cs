namespace Quantum {
  using System;
  using System.Collections.Generic;
  using System.Reflection;
  using System.Text.Json;
  using System.Text.Json.Serialization;

  /// <summary>
  /// Creates <see cref="QuantumJsonDictionaryConverter{TKey, TInteger, TValue}"/> for a
  /// <c>Dictionary&lt;TKey, TValue&gt;</c> whose key is an integer in disguise: an enum (its underlying integer), or a
  /// struct whose serialized fields (<see cref="SerializedFields"/>) are a single field, down a chain of such structs,
  /// that ends in an integer. <c>FP</c> (<c>RawValue</c>), <c>AssetGuid</c> (<c>Value</c>), <c>AssetRef</c> and
  /// <c>AssetRef&lt;T&gt;</c> (<c>Id.Value</c>) are such structs. Such a key is written as that integer in decimal and
  /// read strictly by the integer type's own converter. System.Text.Json writes enum keys by name and reads them
  /// laxly (any case, white space, comma lists), and cannot write a struct as a property name. Plain integer keys keep
  /// System.Text.Json's default contract, which already is this rule.
  /// </summary>
  internal sealed class QuantumJsonDictionaryConverterFactory : JsonConverterFactory {
    /// <inheritdoc/>
    public override bool CanConvert(Type typeToConvert) {
      return typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(Dictionary<,>)
        && TryGetKeyInteger(typeToConvert.GetGenericArguments()[0], out _, out _);
    }

    /// <inheritdoc/>
    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) {
      var arguments = typeToConvert.GetGenericArguments();
      if (!TryGetKeyInteger(arguments[0], out var keyPath, out var integerType)) {
        throw new ArgumentException($"{typeToConvert} is not a dictionary keyed by an enum or a struct that wraps an integer.", nameof(typeToConvert));
      }
      var converterType = typeof(QuantumJsonDictionaryConverter<,,>).MakeGenericType(arguments[0], integerType, arguments[1]);
      return (JsonConverter)Activator.CreateInstance(converterType, keyPath, options.GetConverter(integerType));
    }

    /// <summary>
    /// Whether <paramref name="keyType"/> is an enum or a struct that wraps an integer: <paramref name="integerType"/>
    /// is that integer's type, <paramref name="keyPath"/> the fields from the key down to it (none for an enum).
    /// </summary>
    private static bool TryGetKeyInteger(Type keyType, out FieldInfo[] keyPath, out Type integerType) {
      keyPath = null;
      integerType = null;
      if (keyType.IsEnum) {
        keyPath = Array.Empty<FieldInfo>();
        integerType = Enum.GetUnderlyingType(keyType);
        return true;
      }

      var path = new List<FieldInfo>();
      var type = keyType;
      while (!IsInteger(type)) {
        if (!type.IsValueType || type.IsPrimitive || type.IsEnum) {
          return false;
        }
        var fields = SerializedFields.Of(type);
        if (fields.Length != 1) {
          return false;
        }
        path.Add(fields[0]);
        type = fields[0].FieldType;
      }
      if (path.Count == 0) {
        return false;  // a plain integer key: System.Text.Json's default contract
      }
      keyPath = path.ToArray();
      integerType = type;
      return true;
    }

    private static bool IsInteger(Type type) {
      if (!type.IsPrimitive) {
        return false;
      }
      var code = Type.GetTypeCode(type);
      return code >= TypeCode.SByte && code <= TypeCode.UInt64;
    }
  }
}
