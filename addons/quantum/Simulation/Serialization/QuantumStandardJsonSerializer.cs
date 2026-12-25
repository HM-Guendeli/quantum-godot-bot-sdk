namespace Quantum {
  using System;
  using System.Buffers;
  using System.IO;
  using System.Text;
  using System.Text.Json;

  /// <summary>
  /// The <see cref="IAssetSerializer"/> of Quantum for Godot: standard JSON on System.Text.Json, readable by any JSON
  /// library, with Unity's shape where that is already standard. Also reads and writes <see cref="QuantumReplayFile"/>
  /// and <see cref="ChecksumFile"/>.
  /// <para>
  /// Shapes: the fields Unity serializes (<see cref="SerializedFields"/>), named as declared; <c>FP</c> as
  /// <c>{"RawValue": &lt;int64&gt;}</c>; 64-bit integers as JSON numbers; byte arrays as base64; a dictionary as a JSON
  /// object, an integer, enum, <c>FP</c>, GUID or asset reference key as its integer in decimal (<c>{"65536": ...}</c>).
  /// An object whose declared type is an interface, an abstract class or a class with subtypes carries <c>"$type"</c>,
  /// the short assembly-qualified name (<c>"Quantum.RuntimeConfig, Quantum.Simulation"</c>), unless its type is the
  /// declared type. Config, player and result are written as their interface, so they always carry it, as Quantum's
  /// webhooks expect.
  /// </para>
  /// <para>
  /// Every input is hostile. A <c>"$type"</c> name is only looked up among the concrete subtypes of the declared type in
  /// <see cref="QuantumTypeTable"/>; any other name fails the whole call. Reading sets fields only, never properties,
  /// rejects duplicate property names and keeps System.Text.Json's depth limit.
  /// </para>
  /// Stateless after construction and safe to call from any thread.
  /// </summary>
  public sealed class QuantumStandardJsonSerializer : IAssetSerializer {
    /// <summary>
    /// The JSON property that names the type of a polymorphic object.
    /// </summary>
    public const string TypePropertyName = "$type";

    private readonly JsonSerializerOptions _options;

    /// <summary>
    /// Builds the type table and the serializer options.
    /// </summary>
    public QuantumStandardJsonSerializer() {
      _options = new JsonSerializerOptions {
        TypeInfoResolver = new QuantumJsonTypeInfoResolver(new QuantumTypeTable()),
        AllowDuplicateProperties = false,
        AllowOutOfOrderMetadataProperties = true,
        Converters = { new QuantumJsonDictionaryConverterFactory() },
      };
      _options.MakeReadOnly();
    }

    /// <summary>
    /// The short assembly-qualified name written as <see cref="TypePropertyName"/> for <paramref name="type"/>, as Unity
    /// and Quantum's webhooks write it: <c>"&lt;full name&gt;, &lt;assembly name&gt;"</c>.
    /// </summary>
    internal static string GetTypeName(Type type) {
      if (type == null) {
        throw new ArgumentNullException(nameof(type));
      }
      return $"{type.FullName}, {type.Assembly.GetName().Name}";
    }

    /// <inheritdoc/>
    public void SerializeConfig(Stream stream, IRuntimeConfig config) => Write(stream, config, typeof(IRuntimeConfig));

    /// <inheritdoc/>
    public void SerializePlayer(Stream stream, IRuntimePlayer player) => Write(stream, player, typeof(IRuntimePlayer));

    /// <inheritdoc/>
    public void SerializeResult(Stream stream, IGameResult result) => Write(stream, result, typeof(IGameResult));

    /// <inheritdoc/>
    public void SerializeAssets(Stream stream, AssetObject[] assets) {
      if (assets != null && Array.IndexOf(assets, null) >= 0) {
        throw new ArgumentException("The asset array contains null.", nameof(assets));
      }
      Write(stream, assets, typeof(AssetObject[]));
    }

    /// <inheritdoc/>
    public IRuntimeConfig DeserializeConfig(Stream stream) => Read<IRuntimeConfig>(stream);

    /// <inheritdoc/>
    public IRuntimePlayer DeserializePlayer(Stream stream) => Read<IRuntimePlayer>(stream);

    /// <inheritdoc/>
    public IGameResult DeserializeResult(Stream stream) => Read<IGameResult>(stream);

    /// <inheritdoc/>
    public AssetObject[] DeserializeAssets(Stream stream) {
      var assets = Read<AssetObject[]>(stream);
      if (Array.IndexOf(assets, null) >= 0) {
        throw new JsonException("The asset array contains null.");
      }
      return assets;
    }

    /// <summary>
    /// Writes a replay file.
    /// </summary>
    public void SerializeReplay(Stream stream, QuantumReplayFile replay) => Write(stream, replay, typeof(QuantumReplayFile));

    /// <summary>
    /// Reads a replay file.
    /// </summary>
    public QuantumReplayFile DeserializeReplay(Stream stream) => Read<QuantumReplayFile>(stream);

    /// <summary>
    /// Writes a checksum file.
    /// </summary>
    public void SerializeChecksums(Stream stream, ChecksumFile checksums) => Write(stream, checksums, typeof(ChecksumFile));

    /// <summary>
    /// Reads a checksum file.
    /// </summary>
    public ChecksumFile DeserializeChecksums(Stream stream) => Read<ChecksumFile>(stream);

    /// <summary>
    /// Prints <paramref name="obj"/> as indented JSON of its runtime type.
    /// </summary>
    public string PrintObject(object obj) {
      if (obj == null) {
        return "null";
      }

      var buffer = new ArrayBufferWriter<byte>();
      using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true })) {
        JsonSerializer.Serialize(writer, obj, obj.GetType(), _options);
      }
      return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private void Write(Stream stream, object value, Type declaredType) {
      if (stream == null) {
        throw new ArgumentNullException(nameof(stream));
      }
      if (value == null) {
        throw new ArgumentNullException(nameof(value));
      }
      JsonSerializer.Serialize(stream, value, declaredType, _options);
    }

    private T Read<T>(Stream stream) where T : class {
      if (stream == null) {
        throw new ArgumentNullException(nameof(stream));
      }
      return JsonSerializer.Deserialize<T>(stream, _options) ?? throw new JsonException($"The JSON is null where {typeof(T).FullName} is expected.");
    }
  }
}
