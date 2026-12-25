# Serialization

Godot-free classes compiled into the gameplay assembly (`Quantum` namespace). They decide which fields of a Quantum
type are data and which types a type name in data may create, and they hold the session's `IAssetSerializer`.

| Class | Purpose |
|---|---|
| `SerializedFields` | Unity's field rules: instance fields that are public or `[SerializeField]`/`[SerializeReference]`, not readonly or `[NonSerialized]`; base class fields first, then declaration order. A name serialized twice in a hierarchy throws. |
| `QuantumTypeTable` | For a base class or interface, its concrete subtypes from `Quantum.Engine` and the gameplay assembly, by full name; `TryResolve(baseType, fullName)` for names read from data. Built once at construction. |
| `QuantumStandardJsonSerializer` | `IAssetSerializer` on System.Text.Json: config, player, result and assets, plus `QuantumReplayFile` and `ChecksumFile`. Create one per session: `new QuantumStandardJsonSerializer()`. |
| `QuantumJsonTypeInfoResolver` | Internal: the serializer's System.Text.Json contracts, built from the two classes above. |
| `QuantumJsonDictionaryConverterFactory`, `QuantumJsonDictionaryConverter<TKey, TInteger, TValue>` | Internal: dictionaries keyed by an enum or by a struct that wraps an integer (`FP`, `AssetGuid`, `AssetRef`, `AssetRef<T>`), keyed in JSON by that integer. System.Text.Json writes enum keys by name and reads them laxly, and cannot key a JSON object by a struct. |

The `.tres` asset codec uses `SerializedFields` and `QuantumTypeTable` too, so assets in files and in JSON have the
same fields and the same allowed types.

## JSON shape

Standard JSON that any JSON library reads; Unity's shape where it is already standard. Backends that receive Quantum
webhooks get this:

```json
{
  "$type": "Quantum.RuntimeConfig, Quantum.Simulation",
  "Seed": 7,
  "Map": { "Id": { "Value": 2640765235684814815 } },
  "SimulationConfig": { "Id": { "Value": 440543562436170603 } },
  "SystemsConfig": { "Id": { "Value": 2430278665492933905 } }
}
```

- Fields as declared, in `SerializedFields` order; properties never.
- `FP` is `{"RawValue": <int64>}`: the raw fixed-point value (1.0 is 65536), never a floating-point number. `FPVector3`
  is `{"X": {"RawValue": ...}, "Y": ..., "Z": ...}`.
- 64-bit integers (`long`, `ulong`, GUIDs, raw `FP` values) are JSON numbers, never strings. JavaScript backends need a
  64-bit-aware parser (for example `JSON.parse` with a reviver on the source text, or a BigInt JSON library); a plain
  `JSON.parse` silently rounds values above 2^53.
- Byte arrays are base64 strings.
- A `Dictionary<TKey, TValue>` (DEC-079) is a JSON object in the dictionary's order, keyed by the key as a string.
  One rule covers integer-like keys: a key that is an integer, an enum, or a struct reducing through single serialized
  fields to an integer (`FP`, `AssetGuid`, `AssetRef`, `AssetRef<T>`, down to their `long`) is that integer in
  decimal, written and read by that integer type's own System.Text.Json converter. Enum keys are their underlying
  value, as enum values are (and as the `.tres` codec stores them), so a renamed member keeps its keys; a flags
  combination is one number. `char` and `string` keys are as they are, `bool` keys `"True"`/`"False"`. Values have
  their usual shape:

  ```json
  "Entries": { "65536": { "Name": "one" }, "-9223372036854775808": { "Name": "min" } },
  "ModeNames": { "7": "auto", "0": "off" }
  ```

  Unity's Quantum defines no JSON shape for dictionaries: its serializer is Unity's `JsonUtility`, and its webhook
  manual says dictionaries are not supported.
- `"$type"` is the short assembly-qualified name, `"<full name>, <assembly name>"`, as Unity and Quantum's webhook
  documentation write it. Config, player and result always carry it (they are written as `IRuntimeConfig`,
  `IRuntimePlayer` and `IGameResult`), assets always (written as `AssetObject[]`), and any other object whose declared
  type is an interface, an abstract class or a class with subtypes, such as `[SerializeReference]` component
  prototypes, when its type differs from the declared one. It may appear anywhere in its object when read.
- Replay and checksum files have no `"$type"` at the root.

## Hostile input

Config, player and late-join assets come from other clients and from backends. Reading:

- looks a `"$type"` name up only among the concrete subtypes of the declared type in `QuantumTypeTable`; an unknown
  name, a name of an unrelated type, a test or BCL type, a name with generic arguments or a full assembly name fails;
- needs `"$type"` wherever the declared type cannot be created itself (config, player, result, every asset);
- sets fields only: no property setter runs; constructors and Quantum's `OnAfterDeserialize` do, as in Unity;
- rejects duplicate property names, comments, trailing commas, quoted numbers, out-of-range numbers, trailing content,
  `null` roots and `null` assets, and keeps System.Text.Json's depth limit of 64;
- rejects duplicate dictionary keys, also one key in two forms (`"5"` and `"05"`), and keys that do not parse as the
  key's integer type: `"1.5"` for an `int` or `FP` key, white space (`" 7"`), an out-of-range number (`"-1"` for a
  `ulong`-backed enum), and any enum name, in any case or form (`"Auto"`, `"auto"`, `" Auto "`, `"Auto, Off"`);
- ignores unknown properties, as Unity does.

Any failure throws, and the whole call fails: no partial object is returned. Quantum decompresses config, player and
snapshot bytes before the serializer runs and does not bound the decompressed size; that is reported upstream
(`docs/upstream-reports/quantum-decompression-unbounded.md`), and this code adds no limit of its own.

## Threading

`QuantumTypeTable` and `QuantumStandardJsonSerializer` are immutable after construction and safe to call from any
thread. The serializer holds one `JsonSerializerOptions`, which caches each type's contract on first use; no static
holds an instance. `SerializedFields` is stateless.

## Invariants

- The table holds concrete, non-generic, non-compiler-generated classes of `Quantum.Engine` and the gameplay assembly,
  and nothing else; full names are unique across the two, or construction throws.
- A type name read from data never reaches `Type.GetType` or assembly loading.
- Writing an object whose type the table does not list where `"$type"` is needed throws, so nothing is written that
  could not be read back.

## Tests

`project/Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests/Serialization/`, NUnit run by NUnitLite, no Godot:

```bash
dotnet run --project project/Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests -- --noresult --where "namespace == Quantum.Serialization.Tests"
```

Field rules on test-only types; the table's contents; round trips of config, player, result, every engine and gameplay
asset type, `[SerializeReference]` prototypes, `int64` and `FP` extremes, byte arrays, replay and checksum files, each
output parsed as standard JSON; a filled `CodecDictionaryAsset` (every key kind and value kind of the codec fixture),
its shape and hostile keys; the hostile cases above; every type reachable through serialized fields; one instance
used from eight threads; the unbounded decompression, recorded until Quantum fixes it.
