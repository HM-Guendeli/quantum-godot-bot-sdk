namespace Quantum {
  using System;
  using System.Collections.Concurrent;
  using System.Collections.Generic;
  using System.Threading;
  using Godot;
  using Quantum.Profiling;

  /// <summary>
  /// The game's <see cref="IResourceManager"/> (DEC-051): loads each asset synchronously from its <c>.tres</c> file the
  /// first time Quantum asks for it, using the asset index (<see cref="QuantumAssetIndex"/>) to find the file without
  /// loading anything else. A minimal port of the core of Unity's <c>QuantumUnityDB</c> (DEC-047), without its asset
  /// source kinds, asynchronous loading, scopes, GUID override table and immediate disposal.
  /// <para>
  /// Threads: every file load, <c>Loaded()</c> and <c>Disposed()</c> runs on the main thread, the thread that created the
  /// database (Godot's main thread for <see cref="Global"/>). A request from another thread, such as a threaded system's,
  /// is queued once and waits until the main thread loaded the asset: in <see cref="Update"/>, which Quantum calls on its
  /// main thread between task slices and while it waits for the workers, or in <see cref="UpdateGlobal"/>. The GUID,
  /// path and type tables are built once and never change, so any thread may query them. A database that is disposed
  /// fails every request, also of the threads already waiting (AB open point 7).
  /// </para>
  /// <para>
  /// Security: data from other players reaches assets only as GUIDs and Quantum paths, answered from the index. Nothing
  /// from simulation data becomes a file path, a scene path or a type name; type names resolve only through
  /// <see cref="AssetPropertyCodec.TypeTable"/>, and a loaded file must hold the type and GUID its index entry names.
  /// </para>
  /// </summary>
  public sealed class QuantumAssetDB : IResourceManager {
    /// <summary>The game's asset index, written by the editor (<c>Editor/Assets/QuantumAssetIndexBuilder</c>).</summary>
    public const string IndexFile = "res://QuantumUser/QuantumAssetIndex.tres";

    // Entry states: Unity's (QDB:1072-1083) without the two asynchronous ones, in the same order.
    const int NotLoaded = 0;
    const int Error = 1;
    const int LoadEnqueued = 2;
    const int Loading = 3;
    const int LoadedInvokingCallbacks = 4;
    const int Loaded = 5;
    const int UnloadEnqueued = 6;
    const int Unloading = 7;

    /// <summary>Written on the main thread only, read by any thread.</summary>
    static QuantumAssetDB _global;

    readonly int _mainThreadId;

    // One entry per indexed asset, then one per view; index-aligned arrays. Views have no file and no path.
    readonly Dictionary<AssetGuid, int> _guidToEntry = new();
    readonly Dictionary<string, int> _pathToEntry = new(StringComparer.Ordinal);
    readonly AssetGuid[] _guids;
    readonly string[] _paths;
    readonly string[] _files;
    readonly Type[] _types;
    readonly int[] _states;
    readonly AssetObject[] _assets;
    readonly QuantumAsset[] _resources;
    readonly Exception[] _failures;

    readonly ConcurrentQueue<int> _loadQueue = new();
    readonly ConcurrentQueue<int> _disposeQueue = new();

    // The index's Views and Map entity views sections, kept as read; the dictionaries give the entry's position.
    readonly Dictionary<AssetGuid, int> _views = new();
    readonly string[] _viewScenes;
    readonly string[] _viewRoots;
    readonly int[] _viewBindBehaviours;
    readonly int[] _viewNestedStarts;
    readonly int[] _viewNestedCounts;
    readonly string[] _viewNested;
    readonly Dictionary<AssetGuid, (int Start, int Count)> _mapEntityViews = new();
    readonly string[] _mapEntityViewPaths;

    // The index's Static links section, per map.
    readonly Dictionary<AssetGuid, QuantumStaticLink[]> _staticLinks = new();

    // The Scenes section's level of each baked map: the scene whose outputs hold the map.
    readonly Dictionary<AssetGuid, string> _levelScenes = new();

    volatile bool _disposed;

    /// <summary>
    /// Builds the tables from <paramref name="index"/> on the calling thread, which becomes the database's main thread.
    /// The database keeps the index's view arrays, so the index must not change afterwards. Entries with an invalid GUID
    /// (zero or a reserved type bit), an empty file or path, a type name the type table does not resolve, a GUID or
    /// path of an earlier entry, or an undefined bind behaviour are logged and skipped (QDB:104-113).
    /// </summary>
    /// <exception cref="InvalidOperationException">The index's arrays do not line up.</exception>
    internal QuantumAssetDB(QuantumAssetIndex index) {
      if (index == null) {
        throw new ArgumentNullException(nameof(index));
      }
      var source = string.IsNullOrEmpty(index.ResourcePath) ? "the asset index" : index.ResourcePath;
      if (!index.IsConsistent(out var inconsistency)) {
        throw new InvalidOperationException($"{source}: {inconsistency}. Rebuild it in the editor (Project > Tools > Quantum > Rebuild Asset Index) and bake every scene again.");
      }
      _mainThreadId = System.Environment.CurrentManagedThreadId;

      var guids = new List<AssetGuid>();
      var paths = new List<string>();
      var files = new List<string>();
      var types = new List<Type>();

      for (var i = 0; i < index.AssetGuids.Length; ++i) {
        var guid = new AssetGuid(index.AssetGuids[i]);
        var file = index.AssetFiles[i];
        var path = index.AssetPaths[i];
        string problem = null;
        Type type = null;
        if (!IsValid(guid)) {
          problem = $"invalid GUID {guid.Value}";
        } else if (string.IsNullOrEmpty(file) || string.IsNullOrEmpty(path)) {
          problem = "no file or no Quantum path";
        } else if (!AssetPropertyCodec.TypeTable.TryResolve(typeof(AssetObject), index.AssetTypes[i], out type)) {
          problem = $"'{index.AssetTypes[i]}' is not a concrete Quantum asset type";
        } else if (_guidToEntry.TryGetValue(guid, out var other)) {
          problem = $"GUID {guid.Value} is also the GUID of {files[other]}";
        } else if (_pathToEntry.TryGetValue(path, out other)) {
          problem = $"Quantum path {path} is also the path of {files[other]}";
        }
        if (problem != null) {
          Log.Error($"{source}: asset entry {i} ({file}): {problem}; the entry is skipped.");
          continue;
        }
        _guidToEntry.Add(guid, guids.Count);
        _pathToEntry.Add(path, guids.Count);
        guids.Add(guid);
        paths.Add(path);
        files.Add(file);
        types.Add(type);
      }

      _viewScenes = index.ViewScenes;
      _viewRoots = index.ViewRoots;
      _viewBindBehaviours = index.ViewBindBehaviours;
      _viewNestedCounts = index.ViewNestedCounts;
      _viewNested = index.ViewNested;
      _viewNestedStarts = new int[_viewNestedCounts.Length];
      for (int i = 0, start = 0; i < index.ViewGuids.Length; start += _viewNestedCounts[i], ++i) {
        _viewNestedStarts[i] = start;
        var guid = new AssetGuid(index.ViewGuids[i]);
        string problem = null;
        if (!IsValid(guid)) {
          problem = $"invalid GUID {guid.Value}";
        } else if (string.IsNullOrEmpty(_viewScenes[i])) {
          problem = "no scene";
        } else if (!Enum.IsDefined(typeof(EntityViewBindBehaviour), _viewBindBehaviours[i])) {
          problem = $"undefined bind behaviour {_viewBindBehaviours[i]}";
        } else if (_guidToEntry.TryGetValue(guid, out var other)) {
          problem = $"GUID {guid.Value} is also the GUID of {files[other] ?? "another view"}";
        }
        if (problem != null) {
          Log.Error($"{source}: view entry {i} ({_viewScenes[i]}): {problem}; the entry is skipped.");
          continue;
        }
        _views.Add(guid, i);
        _guidToEntry.Add(guid, guids.Count);
        guids.Add(guid);
        paths.Add(null);
        files.Add(null);
        types.Add(typeof(EntityView));
      }

      _mapEntityViewPaths = index.MapEntityViews;
      for (int i = 0, start = 0; i < index.MapGuids.Length; start += index.MapEntityViewCounts[i], ++i) {
        var guid = new AssetGuid(index.MapGuids[i]);
        if (!IsValid(guid) || _mapEntityViews.ContainsKey(guid)) {
          Log.Error($"{source}: map entity views entry {i}: invalid or repeated map GUID {guid.Value}; the entry is skipped.");
          continue;
        }
        _mapEntityViews.Add(guid, (start, index.MapEntityViewCounts[i]));
      }

      var staticLinks = new Dictionary<AssetGuid, List<QuantumStaticLink>>();
      for (var i = 0; i < index.StaticLinkMaps.Length; ++i) {
        var guid = new AssetGuid(index.StaticLinkMaps[i]);
        var marker = index.StaticLinkMarkers[i];
        if (!IsValid(guid) || string.IsNullOrEmpty(marker) || index.StaticLinkFirsts[i] < 0 || index.StaticLinkCounts[i] < 1) {
          Log.Error($"{source}: static link {i} ({marker}): invalid map GUID {guid.Value}, empty marker path or invalid collider range; the link is skipped.");
          continue;
        }
        if (!staticLinks.TryGetValue(guid, out var links)) {
          staticLinks.Add(guid, links = new List<QuantumStaticLink>());
        }
        links.Add(new QuantumStaticLink(marker, index.StaticLinkFirsts[i], index.StaticLinkCounts[i]));
      }
      foreach (var (guid, links) in staticLinks) {
        _staticLinks.Add(guid, links.ToArray());
      }

      for (int i = 0, start = 0; i < index.ScenePaths.Length; start += index.SceneOutputCounts[i], ++i) {
        var scene = index.ScenePaths[i];
        for (var output = start; output < start + index.SceneOutputCounts[i]; ++output) {
          var guid = new AssetGuid(index.SceneOutputs[output]);
          if (!_guidToEntry.TryGetValue(guid, out var entry) || !typeof(Map).IsAssignableFrom(types[entry])) {
            continue;
          }
          if (string.IsNullOrEmpty(scene) || !_levelScenes.TryAdd(guid, scene)) {
            Log.Error($"{source}: scene entry {i} ({scene}): no scene path, or the map {guid.Value} is also an output of another scene; the map gets no level from this entry.");
          }
        }
      }

      _guids = guids.ToArray();
      _paths = paths.ToArray();
      _files = files.ToArray();
      _types = types.ToArray();
      _states = new int[_guids.Length];
      _assets = new AssetObject[_guids.Length];
      _resources = new QuantumAsset[_guids.Length];
      _failures = new Exception[_guids.Length];
    }

    /// <summary>
    /// The game's database, created on first use from <see cref="IndexFile"/>. <c>Init</c> passes it to every session
    /// that gets no resource manager of its own. It outlives runners; <see cref="QuantumRuntime"/> services it every frame
    /// and disposes it when it leaves the tree at quit, so it is created only while that autoload is in the tree. After
    /// <see cref="Dispose"/> the next use creates a new one.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The first use is not on Godot's main thread, is in the editor process, or is while the
    /// <see cref="QuantumRuntime"/> autoload is not in the tree (plugin disabled, or after it left the tree at quit):
    /// nothing would service or dispose the database. Or the index is missing, does not load or its arrays do not line up.
    /// </exception>
    public static QuantumAssetDB Global {
      get {
        var global = Volatile.Read(ref _global);
        if (global != null) {
          return global;
        }
        if (OS.GetThreadCallerId() != OS.GetMainThreadId()) {
          throw new InvalidOperationException("QuantumAssetDB.Global is created on Godot's main thread: use it there first (Init does) before other threads ask it for assets.");
        }
        if (Engine.IsEditorHint()) {
          throw new InvalidOperationException("QuantumAssetDB.Global exists only in the running game: nothing services it in the editor process. Editor code reads the asset index instead.");
        }
        var runtime = QuantumRuntime.Instance;
        if (!GodotObject.IsInstanceValid(runtime) || !runtime.IsInsideTree()) {
          throw new InvalidOperationException("QuantumAssetDB.Global needs the QuantumRuntime autoload in the tree, which services and disposes it. Enable the Quantum plugin (Project Settings > Plugins), which registers the autoload, and use Global after its _Ready (an autoload listed before it runs first), not after it left the tree at quit.");
        }
        global = LoadIndex();
        Volatile.Write(ref _global, global);
        return global;
      }
    }

    /// <summary>Raised on the calling thread when <see cref="DisposeAsset"/> queues a loaded asset for disposal.</summary>
    public event AssetObjectDisposingDelegate AssetObjectDisposing;

    /// <summary>
    /// Services <see cref="Global"/> if it exists: loads what other threads asked for and completes queued disposals
    /// (<c>Update(false)</c>). <see cref="GodotRunnerFactory.UpdateDB"/>, so every runner calls it after each
    /// <c>Service()</c>, and <see cref="QuantumRuntime"/> calls it every frame. Main thread only.
    /// </summary>
    public static void UpdateGlobal() {
      var global = Volatile.Read(ref _global);
      if (global == null) {
        return;
      }
      global.CheckMainThread(nameof(UpdateGlobal));
      global.ProcessLoadQueue();
      global.ProcessDisposeQueue();
    }

    /// <summary>Disposes <see cref="Global"/> if it exists (<see cref="QuantumRuntime"/> at quit).</summary>
    internal static void DisposeGlobal() {
      Volatile.Read(ref _global)?.Dispose();
    }

    /// <summary>
    /// The asset with <paramref name="guid"/>, loaded on first use, or <see langword="null"/> when the index has no such
    /// GUID. On the main thread the file is loaded and <c>Loaded(this)</c> called before the first return; a call from
    /// <c>Loaded()</c> itself gets the asset. Any other thread waits until the main thread loaded it.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The file is missing, is not a <see cref="QuantumAsset"/> or holds another type or GUID than its index entry, or
    /// <c>Loaded()</c> threw. On another thread the main thread's exception is the inner exception.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The database is disposed.</exception>
    public AssetObject GetAsset(AssetGuid guid) {
      CheckNotDisposed();
      return _guidToEntry.TryGetValue(guid, out var entry) ? GetAsset(entry) : null;
    }

    /// <summary>Whether the asset exists, as <c>ResourceManagerStatic</c> reports it; there is no asynchronous loading.</summary>
    public bool LoadAssetAsync(AssetGuid guid) {
      return _guidToEntry.ContainsKey(guid);
    }

    /// <summary>
    /// Queues a loaded asset for disposal and raises <see cref="AssetObjectDisposing"/>; the next <c>Update(false)</c>
    /// calls <c>Disposed(this)</c> and drops it, unless a request comes first. Any thread.
    /// </summary>
    /// <returns>Whether the asset exists.</returns>
    public bool DisposeAsset(AssetGuid guid) {
      if (!_guidToEntry.TryGetValue(guid, out var entry)) {
        return false;
      }
      if (Interlocked.CompareExchange(ref _states[entry], UnloadEnqueued, Loaded) == Loaded) {
        AssetObjectDisposing?.Invoke(guid);
        _disposeQueue.Enqueue(entry);
      }
      return true;
    }

    /// <summary>The GUID of the asset with the Quantum <paramref name="path"/>, or an invalid GUID. Loads nothing; any thread.</summary>
    public AssetGuid GetAssetGuid(string path) {
      return path != null && _pathToEntry.TryGetValue(path, out var entry) ? _guids[entry] : default;
    }

    /// <summary>The type of the asset with <paramref name="guid"/> as the index names it, or null. Loads nothing; any thread.</summary>
    public Type GetAssetType(AssetGuid guid) {
      return _guidToEntry.TryGetValue(guid, out var entry) ? _types[entry] : null;
    }

    /// <summary>The state of the asset with <paramref name="guid"/>; <see cref="AssetObjectState.NotFound"/> when it is not indexed. Any thread.</summary>
    public AssetObjectState GetAssetState(AssetGuid guid) {
      return _guidToEntry.TryGetValue(guid, out var entry) ? ToObjectState(Volatile.Read(ref _states[entry])) : AssetObjectState.NotFound;
    }

    /// <summary>The next asset, in index order, whose state and type match <paramref name="query"/> (QDB:791-813). Loads nothing; any thread.</summary>
    public bool FindNextAssetGuid(ref AssetObjectQuery query, out AssetGuid guid) {
      ref var next = ref query.ResourceManagerStateValue;
      for (next = Math.Max(next, 0); next < _guids.Length; ++next) {
        if (query.IsMatch(ToObjectState(Volatile.Read(ref _states[next]))) && query.IsMatch(_types[next])) {
          guid = _guids[next++];
          return true;
        }
      }
      guid = default;
      return false;
    }

    /// <summary>
    /// Called by Quantum on its main thread: loads what other threads asked for and, outside the simulation
    /// (<paramref name="inSimulation"/> false), completes queued disposals.
    /// </summary>
    public void Update(bool inSimulation, in Profiler profiler) {
      CheckMainThread(nameof(Update));
      if (!_loadQueue.IsEmpty) {
        using (profiler.Scope("Asset Loading")) {
          ProcessLoadQueue();
        }
      }
      if (!inSimulation) {
        ProcessDisposeQueue();
      }
    }

    /// <summary>
    /// The view registry entry (DEC-036) of the <c>EntityView</c> asset <paramref name="view"/>, read from the index;
    /// loads nothing. Main thread (the view manager).
    /// </summary>
    public bool TryGetView(AssetGuid view, out QuantumViewEntry entry) {
      if (!_views.TryGetValue(view, out var i)) {
        entry = default;
        return false;
      }
      var nested = new NodePath[_viewNestedCounts[i]];
      for (var n = 0; n < nested.Length; ++n) {
        nested[n] = new NodePath(_viewNested[_viewNestedStarts[i] + n]);
      }
      entry = new QuantumViewEntry(_viewScenes[i], new NodePath(_viewRoots[i]), nested, (EntityViewBindBehaviour)_viewBindBehaviours[i]);
      return true;
    }

    /// <summary>
    /// The <c>QuantumEntityView</c> of each map entity of <paramref name="map"/>, relative to the level's
    /// <c>QuantumMap</c> node and index-aligned with <c>Map.MapEntities</c>; an empty path for an entity without a view,
    /// an empty array for a map the index does not list. Loads nothing. Main thread (the view manager).
    /// </summary>
    public NodePath[] GetMapEntityViews(AssetGuid map) {
      if (!_mapEntityViews.TryGetValue(map, out var range)) {
        return Array.Empty<NodePath>();
      }
      var views = new NodePath[range.Count];
      for (var i = 0; i < views.Length; ++i) {
        views[i] = new NodePath(_mapEntityViewPaths[range.Start + i]);
      }
      return views;
    }

    /// <summary>
    /// The toggleable statics of <paramref name="map"/>'s level (DEC-148), in bake order: each marker's path relative to
    /// the level's <c>QuantumMap</c> node and its body's collider indices. The array is the database's: read it, never
    /// change it. Empty for a map the index lists none for. Loads and allocates nothing; any thread.
    /// </summary>
    internal QuantumStaticLink[] GetStaticLinks(AssetGuid map) {
      return _staticLinks.TryGetValue(map, out var links) ? links : Array.Empty<QuantumStaticLink>();
    }

    /// <summary>
    /// The <c>res://</c> path of the level scene whose bake made the map <paramref name="map"/>, from the index's Scenes
    /// section, or <see langword="false"/> for a map the index lists no level for. Loads nothing; any thread. The only
    /// source of a level path (<see cref="QuantumMapLoader"/>): a GUID from simulation data never becomes a path itself.
    /// </summary>
    public bool TryGetLevelScene(AssetGuid map, out string scenePath) {
      return _levelScenes.TryGetValue(map, out scenePath);
    }

    /// <summary>
    /// Calls <c>Disposed(this)</c> on every loaded asset and releases its resource (QDB:1021-1023); requests fail from
    /// now on, also of threads that wait for an asset. If this is <see cref="Global"/>, the next use of
    /// <see cref="Global"/> creates a new database. Main thread only.
    /// </summary>
    public void Dispose() {
      CheckMainThread(nameof(Dispose));
      if (_disposed) {
        return;
      }
      _disposed = true;
      for (var entry = 0; entry < _states.Length; ++entry) {
        if (_assets[entry] != null) {
          Volatile.Write(ref _states[entry], Unloading);
          Unload(entry);
        } else {
          Volatile.Write(ref _states[entry], NotLoaded);
        }
      }
      _loadQueue.Clear();
      _disposeQueue.Clear();
      Interlocked.CompareExchange(ref _global, null, this);
    }

    static QuantumAssetDB LoadIndex() {
      if (!ResourceLoader.Exists(IndexFile)) {
        throw new InvalidOperationException($"The asset index {IndexFile} does not exist. Open the project in the Godot editor with the Quantum plugin enabled: it writes the index.");
      }
      using var resource = ResourceLoader.Load(IndexFile, "", ResourceLoader.CacheMode.Ignore);
      if (resource is not QuantumAssetIndex index) {
        throw new InvalidOperationException($"{IndexFile} did not load as a QuantumAssetIndex. Rebuild it in the editor (Project > Tools > Quantum > Rebuild Asset Index).");
      }
      return new QuantumAssetDB(index);
    }

    /// <summary>The port of <c>GetAssetInternal</c> (QDB:846-960) for synchronous requests.</summary>
    AssetObject GetAsset(int entry) {
      var mainThread = System.Environment.CurrentManagedThreadId == _mainThreadId;
      for (;;) {
        var state = Volatile.Read(ref _states[entry]);
        switch (state) {
          case Loaded:
            return _assets[entry];
          case UnloadEnqueued:
            // A request cancels the pending disposal (QDB:858-869).
            Interlocked.CompareExchange(ref _states[entry], Loaded, UnloadEnqueued);
            continue;
          case Loading or LoadedInvokingCallbacks or Unloading:
            if (mainThread) {
              // A request from Loaded() or Disposed() (QDB:873-878); null while the file itself loads.
              return _assets[entry];
            }
            break;
          default:
            // Not loaded, failed before, or queued by another thread.
            if (mainThread) {
              if (Interlocked.CompareExchange(ref _states[entry], Loading, state) == state) {
                return Load(entry);
              }
              continue;
            }
            if (state != LoadEnqueued) {
              if (Interlocked.CompareExchange(ref _states[entry], LoadEnqueued, state) != state) {
                continue;
              }
              _loadQueue.Enqueue(entry);
            }
            break;
        }

        // Another thread: wait for the main thread (QDB:938-947), then take the result.
        if (WaitForMainThread(entry) == Error) {
          throw new InvalidOperationException($"Loading the asset {Describe(entry)} failed on the main thread.", _failures[entry]);
        }
      }
    }

    /// <summary>Yields until the entry is no longer being loaded or unloaded and returns its state.</summary>
    int WaitForMainThread(int entry) {
      for (;;) {
        Thread.Yield();
        CheckNotDisposed();
        var state = Volatile.Read(ref _states[entry]);
        if (state is not (LoadEnqueued or Loading or LoadedInvokingCallbacks or Unloading)) {
          return state;
        }
      }
    }

    /// <summary>Loads an entry whose state the caller moved to loading. Main thread.</summary>
    AssetObject Load(int entry) {
      QuantumAsset resource = null;
      try {
        AssetObject asset;
        if (_files[entry] == null) {
          // A view: Quantum's EntityView asset has no fields outside Unity, so it has no file (R006 F5).
          asset = AssetObject.Create(typeof(EntityView));
          asset.Guid = _guids[entry];
        } else {
          resource = LoadFile(entry);
          asset = resource.Object;
          asset.Identifier.Path = _paths[entry];
        }
        _resources[entry] = resource;
        _assets[entry] = asset;
        _failures[entry] = null;
        Volatile.Write(ref _states[entry], LoadedInvokingCallbacks);
        asset.Loaded(this);
        Volatile.Write(ref _states[entry], Loaded);
        return asset;
      } catch (Exception e) {
        _assets[entry] = null;
        _resources[entry] = null;
        resource?.Dispose();
        _failures[entry] = e;
        Volatile.Write(ref _states[entry], Error);
        throw;
      }
    }

    /// <summary>
    /// Loads the entry's file, bypassing Godot's resource cache so the database owns its instances, and checks that it
    /// holds the type and GUID of the index entry: the index builder reads files as text and a hand-written file can
    /// differ from what loads.
    /// </summary>
    QuantumAsset LoadFile(int entry) {
      var file = _files[entry];
      if (!ResourceLoader.Exists(file)) {
        throw new InvalidOperationException($"{file}: the asset file does not exist. Rebuild the asset index.");
      }
      var resource = ResourceLoader.Load(file, "", ResourceLoader.CacheMode.Ignore);
      if (resource is not QuantumAsset asset) {
        resource?.Dispose();
        throw new InvalidOperationException($"{file}: the file did not load as a QuantumAsset. Rebuild the asset index.");
      }
      string mismatch = null;
      if (asset.Object == null) {
        mismatch = $"its AssetType '{asset.AssetType}' is not a concrete Quantum asset type";
      } else if (asset.Object.GetType() != _types[entry]) {
        mismatch = $"the asset is a {asset.Object.GetType().FullName}, but the asset index lists a {_types[entry].FullName}";
      } else if (asset.Object.Guid != _guids[entry]) {
        mismatch = $"the asset's GUID {asset.Object.Guid.Value} differs from the GUID {_guids[entry].Value} in the asset index";
      }
      if (mismatch != null) {
        asset.Dispose();
        throw new InvalidOperationException($"{file}: {mismatch}. Rebuild the asset index.");
      }
      return asset;
    }

    void ProcessLoadQueue() {
      while (_loadQueue.TryDequeue(out var entry)) {
        try {
          GetAsset(entry);
        } catch (Exception) when (Volatile.Read(ref _states[entry]) == Error) {
          // Kept in _failures: the waiting thread throws it, as the inner exception of its own.
        }
      }
    }

    void ProcessDisposeQueue() {
      while (_disposeQueue.TryDequeue(out var entry)) {
        if (Interlocked.CompareExchange(ref _states[entry], Unloading, UnloadEnqueued) == UnloadEnqueued) {
          Unload(entry);
        }
      }
    }

    /// <summary>Calls <c>Disposed(this)</c> on an entry the caller moved to unloading and drops it (QDB:975-999). Main thread.</summary>
    void Unload(int entry) {
      var resource = _resources[entry];
      try {
        _assets[entry].Disposed(this);
      } catch (Exception e) {
        Log.Exception($"Disposing the asset {Describe(entry)} failed.", e);
      } finally {
        _assets[entry] = null;
        _resources[entry] = null;
        resource?.Dispose();
        Volatile.Write(ref _states[entry], NotLoaded);
      }
    }

    string Describe(int entry) {
      return _files[entry] != null ? $"{_guids[entry].Value} ({_files[entry]})" : $"{_guids[entry].Value} (a view)";
    }

    void CheckMainThread(string member) {
      if (System.Environment.CurrentManagedThreadId != _mainThreadId) {
        throw new InvalidOperationException($"QuantumAssetDB.{member} runs on the database's main thread only.");
      }
    }

    void CheckNotDisposed() {
      if (_disposed) {
        throw new ObjectDisposedException(nameof(QuantumAssetDB), "The asset database is disposed; QuantumRuntime disposes QuantumAssetDB.Global at quit.");
      }
    }

    static bool IsValid(AssetGuid guid) {
      return guid.IsValid && (guid.Value & AssetGuid.ReservedBits) == 0;
    }

    static AssetObjectState ToObjectState(int state) {
      return state switch {
        NotLoaded => AssetObjectState.NotLoaded,
        Error => AssetObjectState.Error,
        LoadEnqueued or Loading or LoadedInvokingCallbacks => AssetObjectState.Loading,
        Loaded => AssetObjectState.Loaded,
        _ => AssetObjectState.Disposing,
      };
    }
  }
}
