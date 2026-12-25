namespace Quantum {
  using System.Collections.Generic;
  using Godot;
  using Photon.Deterministic;

  /// <summary>
  /// Loads the level of the map the verified frame plays, the Godot counterpart of Unity's <c>AutoLoadSceneFromMap</c>
  /// (<c>QuantumCallbackHandler_UnityCallbacks.UpdateLoading</c>, one scene at a time). Opt-in: placed once in the game's
  /// persistent scene, beside the <see cref="EntityViewManager"/>, it observes one game, found as the view manager finds
  /// it: the first that raises <see cref="CallbackGameInit"/> while it has none, or, when it enters the tree after the
  /// start, the running <see cref="QuantumRunner.Default"/> game.
  /// <para>
  /// On every <see cref="CallbackUpdateView"/> of its game it reads the verified frame's map (a dynamic map: its source
  /// map); a predicted map change, which may still roll back, never loads or frees a level. When that map changes and no
  /// <see cref="QuantumMap"/> for it is in the tree, it looks the level scene up in the asset index
  /// (<see cref="QuantumAssetDB.TryGetLevelScene"/>; nothing from simulation data becomes a path), loads it on a thread
  /// (<see cref="ResourceLoader.LoadThreadedRequest"/>, past Godot's cache, DEC-134) and, once loaded, instantiates it
  /// as its child and frees the level it loaded before, in the same update. A level the game put in the tree itself is
  /// used and never freed. The loader frees its level when the game is destroyed or the loader leaves the tree.
  /// </para>
  /// <para>
  /// Errors are logged once per map: no level in the index, a level scene that does not load, a loaded level without a
  /// <see cref="QuantumMap"/> for the map. The view manager leaves missing levels of a game a loader observes to it
  /// (<see cref="Observes"/>), so nothing is logged while a load runs. Main thread, inside <c>Service()</c>.
  /// </para>
  /// </summary>
  [GlobalClass]
  public partial class QuantumMapLoader : Node {
    /// <summary>The loaders in the tree.</summary>
    static readonly List<QuantumMapLoader> InTree = new();

    /// <summary>The verified frame's map (<c>MapAssetRef</c>) seen last.</summary>
    AssetGuid _frameMap;

    /// <summary>The level map of <see cref="_frameMap"/>: the map itself or a dynamic map's source map.</summary>
    AssetGuid _levelMap;

    /// <summary>The level map handled last: its level loaded, loading, found in the tree, or failed.</summary>
    AssetGuid _handledMap;

    /// <summary>The scene path of the running threaded load, or <see langword="null"/>.</summary>
    string _loadingPath;

    /// <summary>The level map the running load is for.</summary>
    AssetGuid _loadingMap;

    /// <summary>The map whose error was logged last.</summary>
    AssetGuid _errorLogged;

    /// <summary>Emitted after a level this loader loaded entered the tree as its child; at map-change rate.</summary>
    [Signal] public delegate void LevelLoadedEventHandler(Node level);

    /// <summary>The observed game, or <see langword="null"/>.</summary>
    public QuantumGame Game { get; private set; }

    /// <summary>The level this loader loaded and holds, or <see langword="null"/>.</summary>
    public Node Level { get; private set; }

    /// <summary>Whether a level is being loaded.</summary>
    public bool IsLoading => _loadingPath != null;

    /// <summary>
    /// Whether a loader in the tree observes <paramref name="game"/>, so it loads (and reports) the levels of the maps
    /// the game's verified frame plays. Walks the loaders in the tree without allocating. Main thread.
    /// </summary>
    public static bool Observes(QuantumGame game) {
      if (game == null) {
        return false;
      }
      foreach (var loader in InTree) {
        if (loader.Game == game) {
          return true;
        }
      }
      return false;
    }

    /// <summary>
    /// Subscribes to the game callbacks and, without a game, observes the running <see cref="QuantumRunner.Default"/>
    /// game, for a loader in a scene loaded while a session runs.
    /// </summary>
    public override void _EnterTree() {
      InTree.Add(this);
      QuantumCallback.Subscribe(this, (CallbackGameInit c) => OnGameInit(c.Game), onlyWhileProcessing: false);
      QuantumCallback.Subscribe(this, (CallbackGameDestroyed c) => Release(), IsObserved, onlyWhileProcessing: false);
      QuantumCallback.Subscribe(this, (CallbackUpdateView c) => OnUpdateView(c.Game), IsObserved);
      if (Game == null && QuantumRunner.Default?.Game is { } running) {
        Game = running;
      }
    }

    /// <summary>Unsubscribes, frees the level it loaded, drops a running load and forgets the game.</summary>
    public override void _ExitTree() {
      InTree.Remove(this);
      QuantumCallback.UnsubscribeListener(this);
      Release();
    }

    bool IsObserved(IDeterministicGame game) {
      return game != null && game == Game;
    }

    void OnGameInit(QuantumGame game) {
      if (Game == null) {
        Game = game;
      }
    }

    /// <summary>
    /// Follows the verified frame's map: finishes a load that is done, then, once no load runs, handles the map if it
    /// changed. A map change while a load runs waits for that load (Unity's coroutine does the same).
    /// </summary>
    void OnUpdateView(QuantumGame game) {
      var verified = game.Frames.Verified;
      if (verified == null) {
        return;
      }
      var frameMap = verified.MapAssetRef.Id;
      if (frameMap != _frameMap) {
        _frameMap = frameMap;
        _levelMap = verified.Map is DynamicMap dynamicMap && dynamicMap.SourceMap.Id.IsValid ? dynamicMap.SourceMap.Id : frameMap;
      }
      if (_loadingPath != null) {
        if (ResourceLoader.LoadThreadedGetStatus(_loadingPath) == ResourceLoader.ThreadLoadStatus.InProgress) {
          return;
        }
        FinishLoad();
        if (Game != game) {
          // Game code released the loader from the LevelLoaded signal.
          return;
        }
      }
      if (_levelMap != _handledMap) {
        _handledMap = _levelMap;
        ChangeLevel(_levelMap);
      }
    }

    /// <summary>
    /// Makes <paramref name="map"/>'s level the one in the tree: a level already there is used (this loader's own is kept,
    /// another one's frees this loader's), otherwise the index's level scene starts loading. Without a level, the
    /// previous one is freed.
    /// </summary>
    void ChangeLevel(AssetGuid map) {
      if (!map.IsValid) {
        FreeLevel();
        return;
      }
      if (QuantumMap.Find(map) is { } found) {
        if (!IsOwnLevel(found)) {
          FreeLevel();
        }
        return;
      }
      var registry = Game.ResourceManager as QuantumAssetDB ?? QuantumAssetDB.Global;
      if (!registry.TryGetLevelScene(map, out var path)) {
        LogOnce(map, NoLevelSceneMessage(map));
        FreeLevel();
        return;
      }
      var error = ResourceLoader.LoadThreadedRequest(path, nameof(PackedScene), false, ResourceLoader.CacheMode.Ignore);
      if (error != Error.Ok) {
        LogOnce(map, LevelNotLoadedMessage(map, path));
        FreeLevel();
        return;
      }
      _loadingPath = path;
      _loadingMap = map;
    }

    /// <summary>
    /// Takes the finished load: when the verified frame still plays its map, instantiates the level as a child and frees
    /// the previous one; otherwise drops it, and the caller handles the verified frame's new map.
    /// </summary>
    void FinishLoad() {
      var path = _loadingPath;
      var map = _loadingMap;
      var resource = TakeLoad();
      if (resource is not PackedScene scene) {
        resource?.Dispose();
        LogOnce(map, LevelNotLoadedMessage(map, path));
        FreeLevel();
        return;
      }
      if (map != _levelMap) {
        scene.Dispose();
        return;
      }
      // The loader's own copy, past the cache: disposed once instantiated (DEC-134).
      var level = scene.Instantiate();
      scene.Dispose();
      FreeLevel();
      Level = level;
      AddChild(level);
      if (QuantumMap.Find(map) == null) {
        LogOnce(map, NoMapInLevelMessage(map, path));
      }
      EmitSignal(SignalName.LevelLoaded, level);
    }

    /// <summary>
    /// The result of the running load, or <see langword="null"/> when it failed; the load is done afterwards. Blocks
    /// until a load still in progress is done.
    /// </summary>
    Resource TakeLoad() {
      var path = _loadingPath;
      _loadingPath = null;
      _loadingMap = default;
      return ResourceLoader.LoadThreadedGetStatus(path) == ResourceLoader.ThreadLoadStatus.InvalidResource ? null : ResourceLoader.LoadThreadedGet(path);
    }

    /// <summary>Whether <paramref name="map"/> belongs to the level this loader loaded.</summary>
    bool IsOwnLevel(QuantumMap map) {
      var level = Level;
      return level != null && IsInstanceValid(level) && (level == map || level.IsAncestorOf(map));
    }

    /// <summary>Removes the level this loader loaded from the tree and frees it at the end of the frame.</summary>
    void FreeLevel() {
      var level = Level;
      Level = null;
      if (level == null || !IsInstanceValid(level)) {
        return;
      }
      if (level.GetParent() == this) {
        RemoveChild(level);
      }
      level.QueueFree();
    }

    /// <summary>Drops a running load, frees the level it loaded and forgets the game and its maps.</summary>
    void Release() {
      if (_loadingPath != null) {
        TakeLoad()?.Dispose();
      }
      FreeLevel();
      Game = null;
      _frameMap = default;
      _levelMap = default;
      _handledMap = default;
      _errorLogged = default;
    }

    void LogOnce(AssetGuid map, string message) {
      if (_errorLogged != map) {
        _errorLogged = map;
        Log.Error(message);
      }
    }

    internal string NoLevelSceneMessage(AssetGuid map) {
      return $"{Name}: the asset index lists no level scene for the map {map}; its level is not loaded. Bake the level (Project > Tools > Quantum > Bake Current Scene).";
    }

    internal string LevelNotLoadedMessage(AssetGuid map, string scenePath) {
      return $"{Name}: the level scene {scenePath} of the map {map} does not load as a scene; its level is not loaded. Bake the level again.";
    }

    internal string NoMapInLevelMessage(AssetGuid map, string scenePath) {
      return $"{Name}: the level scene {scenePath} has no QuantumMap with the map {map}; its map entities get no view. Bake the level again.";
    }
  }
}
