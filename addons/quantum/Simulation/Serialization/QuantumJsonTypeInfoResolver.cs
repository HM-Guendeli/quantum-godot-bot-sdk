namespace Quantum {
  using System;
  using System.Text.Json;
  using System.Text.Json.Serialization;
  using System.Text.Json.Serialization.Metadata;

  /// <summary>
  /// The System.Text.Json contracts of <see cref="QuantumStandardJsonSerializer"/>. An object is built from Unity's
  /// fields (<see cref="SerializedFields"/>) only; System.Text.Json never reflects its properties, so property getters
  /// and setters never run. Quantum's serialization callbacks are wired, and a type with subtypes in
  /// <see cref="QuantumTypeTable"/> is polymorphic over exactly those subtypes. Every other kind (primitives, strings,
  /// enums, arrays, lists, dictionaries) keeps System.Text.Json's default contract, but dictionaries keyed by an enum or
  /// a struct, which take the options' <see cref="QuantumJsonDictionaryConverterFactory"/>.
  /// </summary>
  internal sealed class QuantumJsonTypeInfoResolver : IJsonTypeInfoResolver {
    private readonly QuantumTypeTable _types;
    private readonly DefaultJsonTypeInfoResolver _defaultResolver = new DefaultJsonTypeInfoResolver();

    public QuantumJsonTypeInfoResolver(QuantumTypeTable types) {
      _types = types ?? throw new ArgumentNullException(nameof(types));
    }

    /// <inheritdoc/>
    public JsonTypeInfo GetTypeInfo(Type type, JsonSerializerOptions options) {
      var typeInfo = JsonTypeInfo.CreateJsonTypeInfo(type, options);
      if (typeInfo.Kind != JsonTypeInfoKind.Object) {
        return _defaultResolver.GetTypeInfo(type, options);
      }

      foreach (var field in SerializedFields.Of(type)) {
        var property = typeInfo.CreateJsonPropertyInfo(field.FieldType, field.Name);
        property.Get = field.GetValue;
        property.Set = field.SetValue;
        typeInfo.Properties.Add(property);
      }

      // as System.Text.Json: a struct, or a class with a public parameterless constructor; never an abstract type
      if (type.IsValueType || (!type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null)) {
        typeInfo.CreateObject = () => Activator.CreateInstance(type);
      }

      if (typeof(ISerializationCallbackReceiver).IsAssignableFrom(type)) {
        typeInfo.OnSerializing = obj => ((ISerializationCallbackReceiver)obj).OnBeforeSerialize();
        typeInfo.OnDeserialized = obj => ((ISerializationCallbackReceiver)obj).OnAfterDeserialize();
      }

      if (!type.IsSealed) {
        foreach (var subtype in _types.GetConcreteTypes(type)) {
          if (subtype == type) {
            continue;
          }
          typeInfo.PolymorphismOptions ??= new JsonPolymorphismOptions {
            TypeDiscriminatorPropertyName = QuantumStandardJsonSerializer.TypePropertyName,
            UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization,
            IgnoreUnrecognizedTypeDiscriminators = false,
          };
          typeInfo.PolymorphismOptions.DerivedTypes.Add(new JsonDerivedType(subtype, QuantumStandardJsonSerializer.GetTypeName(subtype)));
        }
      }

      return typeInfo;
    }
  }
}
