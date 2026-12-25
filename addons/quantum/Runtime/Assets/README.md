# Asset resources, the property codec and the loader (`Runtime/Assets/`)

Quantum assets live in Godot as `.tres` files: one generic resource, `QuantumAsset`, embeds an unchanged
`AssetObject` and stores one property per serialized field, one line per field (DEC-048). The mapping between an
object's fields and flat Godot properties is `AssetPropertyCodec`, which also serves other hosts of Quantum data (the
session starter, the component list). `QuantumAssetDB` is the sessions' resource manager: it loads each asset from its
file the first time Quantum asks for it ([The loader](#the-loader)). Design: `docs/architecture/assets-and-baking.md`
(AB), "Asset resources and the codec" and "Loading: the resource manager", in the Quantum Godot repository. Game
assembly, namespace `Quantum`.

| Class | Does |
|---|---|
| `QuantumAsset` | `[Tool, GlobalClass] Resource, ISerializationListener`. `AssetType` (full type name; an inspector dropdown of the concrete `AssetObject` types of the type table, without `EntityView`), `Guid` (hint `quantum_guid`), `Object` (the embedded asset), `Create(Type)` (a new object with `AssetGuid.NewGuid()` and Quantum's defaults, see Defaults below). The fields are its `_GetPropertyList`, `_Get` and `_Set`. `AssetObject.Identifier` is not a property: the GUID is `Guid`, the path is set by the loader (DEC-050). |
| `AssetPropertyCodec` | `AppendProperties(root, prefix, list)`, `TryGet(root, path, out value)`, `TrySet(root, path, value, out error)` on any object: a class instance, or a boxed struct that is changed in place; each also with an `EntityReferencePaths` for the entity-reference mode ([Entity references](#entity-references)). `CreateMissingObjects(root)`: no null `[Serializable]` class fields, as in Unity. `Copy(root, prefix, mapEntityId)`: a deep copy of the stored fields with every `MapEntityId` passed through a function. `TypeTable` is the one `QuantumTypeTable` that type names in resources resolve through. |
| `EntityReferencePaths` | The entity-reference mode's table: each distinct node path interned once, `GetId(path)` and `GetPath(id)`. One per codec root (`Runtime/Authoring/QuantumComponentList`). |
| `QuantumAssetIndex` | `[Tool] Resource`: the asset index, plain data in packed arrays with no references to asset files (DEC-051). Five sections, each a set of index-aligned arrays; a list per entry is a count per entry plus one flat array: Assets (`AssetGuids`, `AssetPaths`, `AssetFiles`, `AssetTypes`; written by `Editor/Assets/QuantumAssetIndexBuilder`), Views (`ViewGuids`, `ViewScenes`, `ViewRoots`, `ViewBindBehaviours`, `ViewNestedCounts` + `ViewNested`), Map entity views (`MapGuids`, `MapEntityViewCounts` + `MapEntityViews`; from M2), Static links (`StaticLinkMaps`, `StaticLinkMarkers`, `StaticLinkFirsts`, `StaticLinkCounts`: one row per toggleable `QuantumStaticCollider`, sorted by map, DEC-148) and Scenes (`ScenePaths`, `ScenePixelsPerUnit` as `FP` raw values, `SceneOutputCounts` + `SceneOutputs`), written by the baker; bake times are per machine, outside the index (DEC-103, `Editor/Baking/README.md`). `IsConsistent(out error)` checks the lengths. The game's index is `res://QuantumUser/QuantumAssetIndex.tres`, committed. |
| `QuantumAssetDB` | `IResourceManager` (DEC-051): `Global` (created on first use, main thread, from the index), `UpdateGlobal()` (the runner factory's `UpdateDB`), `GetAsset`, `DisposeAsset`, the queries that load nothing (`GetAssetType`, `GetAssetGuid(path)`, `GetAssetState`, `FindNextAssetGuid`, `LoadAssetAsync`), `Update`, `Dispose`, and the view registry: `TryGetView(guid, out QuantumViewEntry)`, `GetMapEntityViews(map)`, the static links of a map (`GetStaticLinks(map)`, internal), and the level scene of a map, `TryGetLevelScene(map, out path)`. |
| `QuantumStaticLink` (internal) | One row of the Static links section: `Marker` (node path relative to the level's `QuantumMap` node), `FirstIndex`, `IndexCount` (the body's collider indices). |
| `QuantumViewEntry` | One view of the registry (DEC-036): `ScenePath`, `Root`, `Nested` (node paths relative to the scene root) and `BindBehaviour` (`Runtime/Views/EntityViewBindBehaviour`). |
| `AssetPropertyResult` | What `TrySet` did: `Unknown` (not a property), `Rejected` (a property, but the value does not fit; `error` says why), `Set`, `ListChanged` (an array count or a `__type`: the host calls `NotifyPropertyListChanged`). |
| `AssetCodecType`, `AssetCodecField`, `AssetCodecValues`, `AssetCodecFieldKind`, `AssetCodecValueKind` (internal) | The per-type model (fields from `SerializedFields`, each with its kind, Godot type, hint and two accessors compiled once with `DynamicMethod`) and the value conversions. |

## Mapping

Fields are Unity's (`SerializedFields`: public or `[SerializeField]`, not static, readonly or `[NonSerialized]`), base
class first, in declaration order. Every field is stored, as Unity stores every field (DEC-060).

| C# field | Godot property |
|---|---|
| `bool`, `sbyte` … `long`, `char`, `string`, `float`, `double` | `BOOL`, `INT` (with the range of the type as a range hint), `STRING`, `FLOAT`; `ulong` as its bit pattern |
| enum, `[Flags]` enum | `INT` with an enum or flags hint (`Name:value`); a `ulong` enum as its bit pattern |
| `FP` | `INT` = `RawValue`, hint string `quantum_fp` (DEC-049) |
| `AssetGuid` | `INT` = the value, hint string `quantum_guid` |
| `AssetRef`, `AssetRef<T>` | `INT` = the GUID, hint string `quantum_asset_ref:<T>` (`Quantum.AssetObject` for `AssetRef`) |
| `MapEntityId` | `INT` = `RawValue` (int32 range); in entity-reference mode a `NODE_PATH` ([Entity references](#entity-references)) |
| array or `List<T>` of the above | one packed array: `bool`/`byte` `PackedByteArray`; 8- to 32-bit integers, their enums and `MapEntityId` `PackedInt32Array` (in entity-reference mode an `Array[NodePath]`); `uint`, 64-bit integers and enums, `FP`, GUIDs and references `PackedInt64Array`; `float` `PackedFloat32Array`; `double` `PackedFloat64Array`; `string` `PackedStringArray`. An element kind with a hint (range, enum, FP, GUID, reference) gives the array Godot's `TYPE_STRING` hint `<element type>/<hint>:<hint string>` (for `FP[]`: `2/0:quantum_fp`), so the inspector edits each element as a single field; the stored array is the same |
| `[Serializable]` struct or class (`FPVector3`, `LayerMask`, ...) | its fields as `Name/Field` |
| array or `List<T>` of them | `Name/count` (an `INT` with usage `ARRAY`: the inspector's array editor) and `Name/<i>/Field` |
| `Dictionary<TKey, TValue>` (DEC-079), keys of the value kinds above but `float` and `double` | `Name/keys`: the keys as one packed array, in the dictionary's order; values of the kinds above: `Name/values`, one packed array of the same length (both with the element hint of a packed array); any other stored kind (struct, class, array, list, dictionary): each value under `Name/<i>` as a field of that type would be (`Name/<i>/Field`, `Name/<i>/count`, ...) |
| `[SerializeReference]` field, array or dictionary | `Name/__type` or `Name/<i>/__type` (full type name, empty for null; an enum hint of the concrete types) before the fields |

Not stored, each reported once per type and process as a Godot error naming the field: `ComponentPrototypeRef` (not
`[Serializable]`; AB open point 8), any other type that is not `[Serializable]`, types of the .NET library other than the
ones above (`Stack<>`, `SortedDictionary<,>`, `BigInteger`, ...: every type in a `System` or `Microsoft` namespace,
whichever assembly holds it; also a class derived from one, such as `class Table : Dictionary<int, int>`, whose
entries would be lost), dictionaries with `float`, `double` or object keys or values the codec cannot store,
abstract types without `[SerializeReference]`, multi-dimensional and nested arrays. Quantum's `ISerializationCallbackReceiver` is not called: outside Unity no engine type implements it.

`QuantumAsset` writes `AssetType` first, then `Guid`, then the codec's properties in the order above (a count before
its elements, a dictionary's keys before its values, a `__type` before the fields it selects), which is the order a
load sets them in.

A dictionary's keys are set whole, so a file never holds a dictionary with half-set keys. Setting them builds a new
dictionary in their order (insertion order is the order a `Dictionary` enumerates); the values stay by position, as in
a resized array, and new entries get a default value (never null, unless `[SerializeReference]`).

## Entity references

A component list (`Runtime/Authoring/`) stores entity references as node paths, relative to the prototype node that owns
the list (DEC-056). The codec does this when its calls get an `EntityReferencePaths` (null is the plain mode above):

| C# value | Godot property in entity-reference mode |
|---|---|
| `MapEntityId`, anywhere a value is stored: a field, a struct or class member, an element's member | `NODE_PATH`, hint `NodePathValidTypes` with `QuantumEntityPrototype`, which asks Godot's picker for prototype nodes only (whether the picker honours it is open until the owner's editor session, T008) |
| array or `List<MapEntityId>`, a dictionary's `MapEntityId` keys or packed values | `ARRAY` of `NodePath` (`Array[NodePath]` in the file), hint `TypeString` with `NodePath` elements of hint `NodePathValidTypes` `QuantumEntityPrototype` (`EntityReferenceArrayHint`) |

The paths are stored as authored and never resolved by the codec. In the object, each `MapEntityId` holds a handle of
its path: the table interns each distinct path once, and `RawValue` is `-(index + 1)`; the empty path is
`MapEntityId.Invalid`. Equal paths are therefore equal dictionary keys (two equal paths as keys are a duplicate key),
and a handle is never a valid map entity (`IsValid` is false), so an object used without resolving never names a wrong
entity: Quantum takes it as no entity.
A value read must be a `NodePath`, or an array of them (typed or not); anything else is rejected. A `MapEntityId` that
is not a handle of the table (one set by code) reads as an empty path.

`AssetPropertyCodec.Copy(root, prefix, mapEntityId)` makes the baker's copies: a deep copy of the fields the codec
stores (other fields keep a new instance's values, as after a save and a load), calling `mapEntityId(id, place)` for
every `MapEntityId` with its property name: `Target`, an element of a packed array `Others/1`, of a dictionary's keys or
packed values `Table/keys/0` and `Table/values/0`. Two dictionary keys mapped to the same value throw
`ArgumentException`.

**Defaults.** Every new object of a `QuantumAsset` (`Create`, the create menu, an `AssetType` change, a file load and
an assembly reload all make it through the `AssetType` setter) gets what a new Unity asset has before any value is set:
`AssetPropertyCodec.CreateMissingObjects` gives every null field and array element of a `[Serializable]` class (not
`[SerializeReference]`) a new instance, down to `MaxDepth`, as Unity's serializer never leaves them null; then
Quantum's own defaults where Quantum defines them outside Unity, which is `SimulationConfig.InitMissingDefaults()`
(the physics layers and layer matrix of a new Unity project). A file's values are set afterwards and replace them, so a
field an older file does not name keeps the default. `AssetObject.Reset` is not called: Quantum's overrides of it
(`SimulationConfig`, `SystemsConfig`) are compiled only for Unity. An object the codec creates below the root gets the
same `CreateMissingObjects` defaults: a value whose `__type` is set, a new element of a grown array or list, a new
dictionary value, a nested object set through a property (so a component picked in a component list's type picker has no
null class fields either).

## Invariants

- **Type names** in a resource (`AssetType`, `__type`) resolve only through `QuantumTypeTable.TryResolve`: the concrete
  types of `Quantum.Engine` and the gameplay assembly assignable to the declared type. They never reach
  `Type.GetType` or assembly loading. An unknown or unrelated name is an error that names the file and the property.
- **Every value is checked** when it is set: the Variant type, the range of the field's type (a 300 is not truncated
  into a `byte`), `0`/`1` for bools, `0` to `MaxCount` (2²⁰) elements, nesting up to `MaxDepth` (10, Unity's limit),
  canonical array indices (no sign, no leading zero), dictionary keys without duplicates (a packed array holds no
  null) and as many values as keys. A value that does not fit is rejected; nothing is truncated.
- **Nothing is lost**: a property the codec does not accept (the type no longer exists, a renamed field, a rejected
  value) is kept verbatim in `QuantumAsset`, listed as storage-only in place of the field's own property, written back
  on save and applied again when the type changes. An unknown property is a warning, a rejected value or type name an
  error. While Godot loads a file the resource has no path yet, so the report waits for the end of the frame.
- **Reload**: before an editor assembly reload `QuantumAsset` saves the codec values in a Godot `Dictionary`; after it,
  the object is rebuilt from the reloaded type and the values are applied again. The kept values, the type name and the
  GUID survive as Godot-typed fields.
- **Unload**: the codec's caches (one model per type, compiled accessors, the type table) are statics of the game
  assembly. They hold types of the game's own load context only and no cache of the base class library, so an editor
  rebuild unloads them with the game assembly (PL section 8; checked by `tests/Editor/HotReloadCheck`).
- Names Godot's `Resource` uses (`resource_name`, `script`, `metadata/...`) are never claimed by `_Set`.

## Threads

`AssetPropertyCodec` is thread-safe: the per-type models are built once under a lock and immutable afterwards, the type
table is immutable. An object passed to it is changed by one thread at a time. `QuantumAsset` is a Godot resource:
Godot's main thread, or the thread that loads it; one thread at a time. Errors reported while a file loads are pushed
from the main thread's next idle time.

## Performance

Codec cost per property, measured by I006 (exclusive machine, `Debug` build in headless Godot 4.7.2, median of 7
trials in each of 3 processes; Windows 11, .NET 10): the R005 spike's uncached reflection against the cached
accessors, same objects, same property names.

| Object (properties) | Before: get / set | After: get / set |
|---|---|---|
| `CodecKindsAsset`, every field kind (116) | 9.1–9.2 / 9.3–9.4 µs | 0.35 / 0.19–0.20 µs |
| `SimulationConfig` (94) | 4.9–5.1 / 5.1–5.2 µs | 0.15–0.16 / 0.13–0.14 µs |
| `CharacterController3DConfig` (20) | 2.3 / 2.4 µs | 0.09 / 0.08 µs |
| `PhysicsMaterial` (5) | 0.83–0.85 / 0.90–0.92 µs | 0.07 / 0.06 µs |

The spike's cost grew with the number of fields (it listed them again for every path token); the cached codec's is a
dictionary lookup per token. Godot's own `Object.Get`/`Set` into a `QuantumAsset`, the path a load or the inspector
takes, costs 1.0–2.2 µs per property, so the codec is now a small part of it.

A `Dictionary` has no index, so a value under `Name/<i>` is found by walking the entries before it: setting or reading
every property of a dictionary of structs costs O(n²). Measured once (same machine and build, four properties per
entry): 1 000 entries 22 ms to set and 60 ms to list and read, 10 000 entries 0.8 s and 1.0 s. Keys and packed values
are linear (100 000 entries: 28 ms). An asset's dictionary is a lookup table; larger data belongs in arrays.

## The loader

`QuantumAssetDB` is a minimal port of the core of Unity's `QuantumUnityDB` (DEC-047, DEC-051): one kind of source, a
`.tres` file, loaded synchronously. Unity's source kinds, asynchronous loading, scopes, GUID override table, editor
instances and immediate disposal are left out. Sessions get it from `Init*` when the caller passes no resource
manager of its own.

```csharp
var arguments = new SessionRunner.Arguments { DeltaTimeType = SimulationUpdateTime.EngineDeltaTime };
var config = QuantumAssetDB.Global.GetAssetGuid("QuantumUser/Resources/SimulationConfig");   // a Quantum path
arguments.InitForLocal(new RuntimeConfig { SimulationConfig = new AssetRef<SimulationConfig>(config) }, sessionConfig);
```

**Creation.** `Global` is created on first use from `res://QuantumUser/QuantumAssetIndex.tres`, on Godot's main thread,
whose id it records (`QDB:101`), and only while the `QuantumRuntime` autoload is in the tree, which services and
disposes it. Its first use from another thread, in the editor process, with the plugin disabled or after
`QuantumRuntime` left the tree at quit throws `InvalidOperationException` that names the fix; a missing index, one that
does not load and one whose arrays do not line up throw with the fix. The GUID and path tables are built once; an entry
with an invalid GUID (zero or a reserved type bit), no file or path, a type name the type table does not resolve, the
GUID or path of an earlier entry, or an undefined bind behaviour is logged with Quantum's `Log.Error` and skipped, as
Unity skips conflicts (`QDB:104-113`). The index is loaded bypassing Godot's cache and released; the database keeps
plain arrays only.

**Entry states**, Unity's without the two asynchronous ones (`QDB:1072-1083`), each changed with `Interlocked`:

| State | `AssetObjectState` | Meaning |
|---|---|---|
| not loaded | `NotLoaded` | never loaded, or disposed |
| error | `Error` | the last load failed; the next request tries again |
| load enqueued | `Loading` | another thread asked; the main thread loads it at its next `Update` |
| loading, loaded invoking callbacks | `Loading` | the main thread reads the file, then runs `Loaded(this)` |
| loaded | `Loaded` | |
| unload enqueued, unloading | `Disposing` | `DisposeAsset` queued it; `Update(false)` runs `Disposed(this)` |

**Main-thread `GetAsset`** (`GetAssetInternal`, `QDB:846-960`): an unknown GUID gives `null`. Otherwise the file is
loaded with `ResourceLoader.Load(file, "", CacheMode.Ignore)`, so the database owns its instances and never shares
them with Godot's cache. It must be a `QuantumAsset` whose object has the index entry's type and GUID; anything else
is an `InvalidOperationException` that names the file (the builder reads files as text, so a hand-written file can
differ from what loads). `Identifier.Path` is set from the index, then `Loaded(this)` runs; a request from inside
`Loaded()` gets the asset. A failure marks the entry as error, releases the resource and rethrows. A view entry has no
file: it gives Quantum's `EntityView` asset with its GUID (R006 F5).

**Other threads** move the entry to "load enqueued", put it once on a `ConcurrentQueue` and yield (`Thread.Yield()`)
until it is loaded or failed (`QDB:926-947`); a failure reaches them as an `InvalidOperationException` with the main
thread's exception inside. The main thread drains the queue in `Update(true)`, which Quantum calls between task slices
and while it waits for the workers, in `Update(false)` and in `UpdateGlobal()`, which every runner calls after
`Service()` and `QuantumRuntime` every frame. So every load, `Loaded()` and `Disposed()` runs on the main thread.

**Fail fast (AB open point 7).** Unity's worker request waits forever while nothing services the database.
`QuantumRuntime` services `Global` every frame, so a request from another thread outside a session is served by the next
frame. Where nothing can service a database, requests fail at once instead: `Global` is created only on the main thread
while `QuantumRuntime` is in the tree (so a waiting request is always served and loaded assets are always disposed), and
a disposed database throws `ObjectDisposedException`, also to the threads already waiting. A database other than
`Global` (the tests') is serviced by whoever owns it, as a `FrameEmulator` does through Quantum's task wait.

**Disposal.** `DisposeAsset` moves a loaded entry to "unload enqueued", raises `AssetObjectDisposing` and queues it
(`QDB:694-721`); `Update(false)` (never `Update(true)`, which runs inside the simulation) calls `Disposed(this)`,
releases the resource and marks the entry not loaded, so a later `GetAsset` loads the file again. A request for an
entry that waits for disposal cancels it (`QDB:858-869`). `Dispose()`, main thread, calls `Disposed` on every loaded
asset and releases its resource (`QDB:1021-1023`); the database then fails every request, and if it was `Global` the
next use of `Global` creates a new one. `QuantumRuntime._ExitTree` disposes `Global` after it shut the runners down,
so no Godot resource is left to the finalizer at quit.

**Queries load nothing.** `GetAssetType`, `GetAssetGuid(path)`, `GetAssetState`, `FindNextAssetGuid` (index order,
by state and type, `QDB:791-813`) and `LoadAssetAsync` (existence only, as `ResourceManagerStatic`) read the tables,
which never change after creation, so any thread may call them. `TryGetView` and `GetMapEntityViews` read the index's
Views and Map entity views sections (written by the baker: views from M1, map entity views from M2) and build new
`NodePath`s for each call; they are main-thread calls of the view manager. `TryGetLevelScene(map, out scenePath)` reads
the Scenes section, mapped once at creation: the level of a map is the scene whose outputs hold the map's GUID as a
`Map` entry; a second scene with the same map, or one without a path, is logged and gives none. Any thread; the map
loader (`QuantumMapLoader`) is its caller. `GetStaticLinks(map)` (internal) returns the Static links rows of a map as one
shared array built at creation (rows with an invalid map GUID, an empty marker path or an empty range are logged and
skipped); it allocates nothing, so the view manager asks it on every update, and the level's `QuantumMap` resolves the
rows once.

**Security.** Data from other players reaches assets only as GUIDs and Quantum paths, and both are answered from the
index: an unknown GUID gives `null`, an unknown path an invalid GUID. Nothing from simulation data becomes a file
path, a scene path or a type name (AB "Security", DEC-036). The index is the game's own file, inside its exported
pack; its entries are validated as above, and a loaded file must match its entry.

## How to test

```bash
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip>
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite AssetPropertyCodecSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumAssetSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite QuantumAssetDBSuite
dotnet run tools/check.cs -- --godot <Godot zip> --quantum-package <Quantum release zip> --suite HotReloadCheck
```

`project/tests/Assets/`: `QuantumAssetSuite` (R005 E2's round trip of every field kind and every engine and gameplay
asset type through a `.tres` file, seeded random values compared field by field; dictionaries of every key kind and
value kind through a file, in order, and keys from a file that repeat or do not fit; the FP stress set of 26 001 raw values
with the extremes; unknown properties kept while the type is missing; rejected values kept; foreign type names refused
with file and property; `Create`; the hints; Quantum's defaults on new and loaded assets, a file's values over them; a `SimulationConfig` made with `Create`, saved and loaded starts a local session) and `AssetPropertyCodecSuite` (R006 E1's component prototypes in a
`ComponentPrototypeSet` root through Godot's text format; the `ComponentPrototypeRef` and .NET library type errors;
dictionary keys and values, set and read by path; type names only through the table; values that do not fit; paths that are not properties; a `MapEntityId` as its raw value; entity-reference mode in every place a `MapEntityId` can sit, through Godot's text format, equal paths as equal keys and the values it rejects; `Copy` with every place). The fixtures are gameplay types of the development
project, `QuantumUser/Simulation/CodecFixtures/`. The hot-reload check creates, saves, loads and edits assets before the
rebuild and compares every property after it. The test values avoid two known Godot issues of the text format
(`docs/known-godot-issues/godot-text-writer-float32-digits.md`, `godot-text-parser-double-rounding.md`): a `double` field
can change by a few ULPs through a `.tres`; `float`, integer and `FP` fields are exact.

`QuantumAssetDBSuite` tests the loader: one load and one `Loaded()` per asset and the request from inside `Loaded()`;
unknown GUIDs; queries from the main thread and another thread that load nothing; index entries that are skipped and an
index whose arrays do not line up; views and map entity views from an index written by the test; level scenes from its Scenes section; a missing file, a plain
resource, another GUID and another type than the index entry, also requested from another thread; queued, cancelled and
completed disposal, reload and `Dispose()`; a `FrameEmulator` with `ThreadCount` 4 whose threaded system
(`AssetRequestSystem`, test code) requests unloaded assets from the task runner's threads: each loads once, every load
and `Loaded()` on the main thread; open point 7 (a waiting thread fails when the database is disposed, `Global` from
another thread, `Global` while `QuantumRuntime` is out of the tree, `QuantumRuntime` serving a request outside a
session); a local session started without a resource manager that simulates with the `SimulationConfig` of a `.tres`
file; `QuantumRuntime` leaving the tree disposes `Global`. Most cases write their files to `user://tests/asset-db/` and
build the index in memory; the `Global` cases use the committed fixtures `tests/Assets/LoaderFixtures/` (listed in the
project's index; `StarterLevelMap` and `StarterLevelMeshData` are a baked level's outputs for `StaticsBakerSuite`,
`Editor/Baking/README.md`). The probe asset type is gameplay code of the development project,
`QuantumUser/Simulation/LoaderFixtures/`. The threaded test system needs unsafe code, which `Build/Quantum.Godot.targets`
allows in every game project (DEC-088).
