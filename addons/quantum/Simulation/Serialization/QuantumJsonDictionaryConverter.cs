namespace Quantum {
  using System;
  using System.Collections.Generic;
  using System.Reflection;
  using System.Text.Json;
  using System.Text.Json.Serialization;

  /// <summary>
  /// A <c>Dictionary&lt;TKey, TValue&gt;</c> whose key is an integer of type <typeparamref name="TInteger"/> in disguise
  /// (an enum or a struct that wraps one, <see cref="QuantumJsonDictionaryConverterFactory"/>), as a JSON object keyed
  /// by that integer, exactly as a dictionary with <typeparamref name="TInteger"/> keys: <c>{"65536": ...}</c> for the
  /// key <c>FP._1</c>, <c>{"7": ...}</c> for an enum member of value 7. Values use the options' contracts, so
  /// <c>"$type"</c>, field rules and the depth limit apply to them as anywhere else. Keys are read by System.Text.Json's
  /// own converter for <typeparamref name="TInteger"/>; a key that is not such an integer (an enum name, white space, a
  /// fraction, out of range), or that is there twice (also in two forms, <c>"5"</c> and <c>"05"</c>), fails the call.
  /// Entries keep their order.
  /// </summary>
  internal sealed class QuantumJsonDictionaryConverter<TKey, TInteger, TValue> : JsonConverter<Dictionary<TKey, TValue>>
    where TInteger : struct {
    private readonly FieldInfo[] _keyPath;
    private readonly JsonConverter<TInteger> _integerConverter;

    public QuantumJsonDictionaryConverter(FieldInfo[] keyPath, JsonConverter<TInteger> integerConverter) {
      _keyPath = keyPath ?? throw new ArgumentNullException(nameof(keyPath));
      _integerConverter = integerConverter ?? throw new ArgumentNullException(nameof(integerConverter));
    }

    /// <inheritdoc/>
    public override Dictionary<TKey, TValue> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
      if (reader.TokenType != JsonTokenType.StartObject) {
        throw new JsonException($"Expected a JSON object for {typeToConvert}, got {reader.TokenType}.");
      }

      var dictionary = new Dictionary<TKey, TValue>();
      while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName) {
        var key = _integerConverter.ReadAsPropertyName(ref reader, typeof(TInteger), options);
        reader.Read();
        var value = JsonSerializer.Deserialize<TValue>(ref reader, options);
        if (!dictionary.TryAdd(ToKey(key), value)) {
          throw new JsonException($"The key {key} is there twice in {typeToConvert}.");
        }
      }
      return dictionary;
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, Dictionary<TKey, TValue> value, JsonSerializerOptions options) {
      writer.WriteStartObject();
      foreach (var pair in value) {
        _integerConverter.WriteAsPropertyName(writer, ToInteger(pair.Key), options);
        JsonSerializer.Serialize(writer, pair.Value, options);
      }
      writer.WriteEndObject();
    }

    // An enum key has no fields on its path: a boxed integer unboxes as an enum of that underlying type and back.
    private TKey ToKey(TInteger value) {
      object boxed = value;
      for (var i = _keyPath.Length - 1; i >= 0; --i) {
        var outer = Activator.CreateInstance(_keyPath[i].DeclaringType);
        _keyPath[i].SetValue(outer, boxed);
        boxed = outer;
      }
      return (TKey)boxed;
    }

    private TInteger ToInteger(TKey key) {
      object boxed = key;
      foreach (var field in _keyPath) {
        boxed = field.GetValue(boxed);
      }
      return (TInteger)boxed;
    }
  }
}
