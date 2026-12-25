#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections;
  using System.Collections.Generic;
  using System.Diagnostics;
  using System.Globalization;
  using System.IO;
  using System.Linq;
  using System.Reflection;
  using Godot;
  using Photon.Deterministic;

  /// <summary>
  /// Bakes scenes into the asset index and the bake outputs (AB "Bake outputs, identity and triggers", DEC-057,
  /// DEC-060). A scene is read from its file, never from the editor's open copy, and never written. A scene is baked
  /// when its root node is a <see cref="QuantumEntityView"/> or has one as a direct child (one view entry), when it
  /// owns a <see cref="QuantumMap"/> (a level: a <c>Map</c> output with its statics, <see cref="StaticsBaker"/>, and its
  /// map entities, <see cref="PrototypeBaker"/>, whose view paths go into the map entity views, and with mesh statics a
  /// <c>BinaryData</c> output with the triangles), or when its root has a <see cref="QuantumEntityPrototype"/> child (a
  /// entity prototype scene: an <c>EntityPrototype</c> output, whose nested members' view paths go into the view entry); it gets a record
  /// (path, pixels per unit, output GUIDs). Other scenes are not recorded. Its bake time, and for a scene with outputs the
  /// gameplay assembly's MVID, are kept per machine (<see cref="QuantumBakeTimes"/>, DEC-103), not in the committed index. Outputs are <see cref="QuantumAsset"/> files
  /// <c>QuantumUser/Baked/&lt;GUID&gt;.tres</c>, written only when their content changes. Each GUID belongs to one
  /// scene. After the scenes, the index is saved when the baker's sections changed and <see cref="QuantumAssetIndexBuilder"/> rebuilds
  /// its Assets section. Paths are relative to a project root, <c>res://</c> for the game. Errors are returned, not
  /// printed. Editor main thread; it needs no <c>EditorInterface</c>, so a headless game process can bake too (tests).
  /// </summary>
  public static class QuantumSceneBaker {
    /// <summary>The script of <see cref="QuantumEntityView"/>, which every view script derives from.</summary>
    static readonly string ViewScriptPath = typeof(QuantumEntityView).GetCustomAttribute<ScriptPathAttribute>()!.Path;

    /// <summary>
    /// Gives every view of the scene <paramref name="sceneRoot"/> whose GUID is invalid (zero, or a reserved type bit
    /// set) <see cref="AssetGuid.NewGuid"/>, and returns how many it gave. The scene's views are the root and the nodes
    /// it owns that are not the root of an instanced scene: an instanced scene keeps the GUIDs of its own file. Works
    /// on view scripts that are not tool scripts, whose nodes the editor holds as placeholders: views are recognized by
    /// their script's base scripts and the GUID is set as a property. The editor plugin calls it right before a scene is
    /// saved, so the GUID is saved with it.
    /// </summary>
    public static int AssignViewGuids(Node sceneRoot) {
      var assigned = 0;
      foreach (var node in OwnNodes(sceneRoot)) {
        if (IsView(node) && !IsValidGuid(node.Get(QuantumEntityView.PropertyName.ViewGuid).AsInt64())) {
          node.Set(QuantumEntityView.PropertyName.ViewGuid, AssetGuid.NewGuid().Value);
          ++assigned;
        }
      }
      return assigned;
    }

    /// <summary>
    /// Gives the <see cref="QuantumMap"/> nodes of the scene <paramref name="sceneRoot"/> a new
    /// <see cref="QuantumMap.MapGuid"/> and <see cref="QuantumMap.MeshDataGuid"/> where they are invalid (zero, or a
    /// reserved type bit set), and returns how many GUIDs it gave. The scene's map nodes are found as its views are
    /// (<see cref="AssignViewGuids"/>): a level instanced in the scene keeps the GUIDs of its own file. The editor plugin
    /// calls it right before a scene is saved, so the GUIDs are saved with it.
    /// </summary>
    public static int AssignMapGuids(Node sceneRoot) {
      var assigned = 0;
      foreach (var node in OwnNodes(sceneRoot)) {
        if (node is not QuantumMap map) {
          continue;
        }
        if (!IsValidGuid(map.MapGuid)) {
          map.MapGuid = AssetGuid.NewGuid().Value;
          ++assigned;
        }
        if (!IsValidGuid(map.MeshDataGuid)) {
          map.MeshDataGuid = AssetGuid.NewGuid().Value;
          ++assigned;
        }
      }
      return assigned;
    }

    /// <summary>
    /// Gives the root prototype node of the scene <paramref name="sceneRoot"/> (a <see cref="QuantumEntityPrototype"/> child of
    /// the root that the scene owns) a new <see cref="QuantumEntityPrototype.PrototypeGuid"/> where it is invalid (zero,
    /// or a reserved type bit set), and returns how many GUIDs it gave. Other prototype nodes keep theirs (unused), and
    /// an entity prototype scene instanced in the scene keeps the GUID of its own file. The editor plugin calls it right before a scene is
    /// saved, so the GUID is saved with it.
    /// </summary>
    public static int AssignPrototypeGuids(Node sceneRoot) {
      var assigned = 0;
      for (int i = 0, count = sceneRoot.GetChildCount(); i < count; ++i) {
        if (sceneRoot.GetChild(i) is QuantumEntityPrototype prototype && prototype.Owner == sceneRoot && !IsValidGuid(prototype.PrototypeGuid)) {
          prototype.PrototypeGuid = AssetGuid.NewGuid().Value;
          ++assigned;
        }
      }
      return assigned;
    }

    /// <summary>
    /// Bakes <paramref name="scenes"/> into the project under <paramref name="root"/>: each is read from its file and
    /// recorded, or its record is removed when the file is gone or the scene is no longer baked. A scene with an error
    /// keeps its previous record and outputs; the others are applied. <paramref name="tresFiles"/> are the project's
    /// <c>.tres</c> files for the index rebuild that follows (the written and deleted outputs are accounted for).
    /// </summary>
    public static QuantumBakeResult Bake(string root, IReadOnlyList<string> scenes, IReadOnlyList<string> tresFiles) {
      return Run(root, scenes, tresFiles, deleteOrphans: false);
    }

    /// <summary>
    /// "Bake all scenes": bakes <paramref name="sceneFiles"/> and every recorded scene path under the root
    /// (<see cref="IsScenePathUnder"/>; a deleted scene loses its record), then deletes the files in <see cref="QuantumAssetIndexBuilder.BakedFolder"/> that no record claims.
    /// </summary>
    public static QuantumBakeResult BakeAll(string root, IReadOnlyList<string> sceneFiles, IReadOnlyList<string> tresFiles) {
      return Run(root, sceneFiles.Concat(RecordedScenes(root)).ToList(), tresFiles, deleteOrphans: true);
    }

    /// <summary>
    /// The recorded scenes under <paramref name="root"/> that are stale, in path order: the file is gone, this machine
    /// has no bake time for it (<see cref="QuantumBakeTimes"/>: a fresh clone), it or a dependency (followed recursively
    /// through <c>ResourceLoader.GetDependencies</c>) is newer than the bake time or missing, the project setting
    /// <see cref="GodotSpace.PixelsPerUnitSetting"/> differs from the recorded value, or the scene has outputs (a level
    /// or an entity prototype scene) that were not baked with the gameplay assembly loaded now (<see cref="QuantumBakeTimes.GameplayMvid"/>;
    /// view scenes bake no gameplay types). An index that does not load has
    /// no records here; the index rebuild reports it. A record that is no scene path under the root
    /// (<see cref="IsScenePathUnder"/>) is left out unread; the next bake reports it.
    /// </summary>
    public static List<string> StaleScenes(string root) {
      var stale = new List<string>();
      using var index = QuantumAssetIndexBuilder.LoadIndex(root + QuantumAssetIndexBuilder.IndexFile, new List<string>(), out _);
      var stamps = QuantumBakeTimes.Load(root);
      var pixelsPerUnit = CurrentPixelsPerUnit();
      var gameplayMvid = QuantumBakeTimes.GameplayMvid;
      for (var i = 0; i < index.ScenePaths.Length; ++i) {
        var scene = index.ScenePaths[i];
        if (!IsScenePathUnder(root, scene)) {
          continue;
        }
        if (!SceneFileExists(scene) || index.ScenePixelsPerUnit[i] != pixelsPerUnit || !stamps.TryGetValue(scene, out var stamp)
          || (index.SceneOutputCounts[i] > 0 && stamp.GameplayMvid != gameplayMvid)
          || NewestModifiedTime(scene, out var missing) > stamp.Time || missing != null) {
          stale.Add(scene);
        }
      }
      stale.Sort(StringComparer.Ordinal);
      return stale;
    }

    /// <summary>
    /// The scenes to bake after files were moved or renamed: for each move in <paramref name="moves"/> (new path → path
    /// before the move) whose old or new path is recorded under <paramref name="root"/>, both paths, in path order. A
    /// moved file keeps its modification time, so its new path is not stale; baking both paths in one bake records the
    /// new one with the scene's GUIDs and removes the old one. Moves of other files are left out, and so are records that
    /// are no scene path under the root (<see cref="IsScenePathUnder"/>).
    /// </summary>
    public static List<string> MovedScenes(string root, IEnumerable<KeyValuePair<string, string>> moves) {
      var recorded = new HashSet<string>(RecordedScenes(root), StringComparer.Ordinal);
      var scenes = new SortedSet<string>(StringComparer.Ordinal);
      foreach (var (newPath, oldPath) in moves) {
        if (recorded.Contains(oldPath) || recorded.Contains(newPath)) {
          scenes.Add(oldPath);
          scenes.Add(newPath);
        }
      }
      return scenes.ToList();
    }

    /// <summary>Every scene file (<c>.tscn</c>, <c>.scn</c>) under <paramref name="directory"/>, as the editor's file system lists it.</summary>
    public static List<string> ListSceneFiles(EditorFileSystemDirectory directory) {
      var files = new List<string>();
      AddSceneFiles(directory, files);
      return files;
    }

    /// <summary>Whether <paramref name="path"/> names a scene file the baker reads: <c>.tscn</c> or <c>.scn</c>, in any case.</summary>
    public static bool IsSceneFile(string path) {
      return path.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".scn", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether the scene path <paramref name="path"/>, read from the index, is one the baker may read: it starts with
    /// <paramref name="root"/>, is a scene file (<see cref="IsSceneFile"/>), and no name below the root is made only of
    /// dots and spaces. That excludes <c>..</c>, the forms Windows reads as <c>..</c> (it trims trailing dots and
    /// spaces), <c>.</c> and empty names; <c>\</c> counts as a separator, as it does on Windows. The index is a project
    /// file, so a path outside the root is never loaded or stat'ed.
    /// </summary>
    static bool IsScenePathUnder(string root, string path) {
      return path.StartsWith(root, StringComparison.Ordinal) && IsSceneFile(path)
        && path[root.Length..].Split('/', '\\').All(name => name.Trim('.', ' ').Length > 0);
    }

    /// <summary>The output file of the asset <paramref name="guid"/>: <c>&lt;root&gt;QuantumUser/Baked/&lt;16 hex digits&gt;.tres</c>.</summary>
    public static string OutputPath(string root, long guid) {
      return root + QuantumAssetIndexBuilder.BakedFolder + guid.ToString("X16", CultureInfo.InvariantCulture) + ".tres";
    }

    /// <summary>The project setting <see cref="GodotSpace.PixelsPerUnitSetting"/> now, as an <c>FP</c> raw value.</summary>
    /// <remarks>
    /// Read on every call, not <see cref="GodotSpace.PixelsPerUnit"/>, which is read once per assembly load: in the
    /// editor a changed setting reaches it only after the next assembly reload.
    /// </remarks>
    internal static long CurrentPixelsPerUnit() {
      return FP.FromFloat_UNSAFE(GodotSpace.ReadPixelsPerUnit()).RawValue;
    }

    static QuantumBakeResult Run(string root, IReadOnlyList<string> scenes, IReadOnlyList<string> tresFiles, bool deleteOrphans) {
      var watch = Stopwatch.StartNew();
      var bakes = scenes.Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).Select(Read).ToList();
      try {
        return Apply(root, bakes, tresFiles, deleteOrphans, watch);
      } finally {
        foreach (var bake in bakes) {
          bake.Dispose();
        }
      }
    }

    /// <summary>
    /// Reads one scene file: whether it is baked, its bake time, its views, its level or entity prototype outputs and its map entity
    /// views, converted with the pixels-per-unit setting as it is now. The scene is loaded past Godot's resource
    /// cache with its dependencies (<c>CacheMode.IgnoreDeep</c>) and instantiated without entering the tree, so none of
    /// its scripts runs; in the editor a view script that is not a tool script is a placeholder, so values are read as
    /// properties. The load leaves no resource in the cache, where a C# resource whose wrapper the GC collected crashes the
    /// next load of its path (X008, <c>docs/known-godot-issues/godot-dotnet-collected-wrapper-reload-crash.md</c>): every
    /// resource of the scene is the bake's own, and it disposes the component lists and shapes it reads. Resources others
    /// hold in the cache are not used.
    /// </summary>
    internal static QuantumSceneBake Read(string scenePath) {
      var bake = new QuantumSceneBake(scenePath) { PixelsPerUnit = CurrentPixelsPerUnit() };
      if (!SceneFileExists(scenePath)) {
        return bake;
      }
      bake.BakeTime = NewestModifiedTime(scenePath, out var missing);
      if (missing != null) {
        bake.Errors.Add($"{scenePath}: its dependency {missing} does not exist; the scene is not baked.");
        return bake;
      }
      // Past the cache, dependencies included: every resource the load creates is the bake's own and none is cached.
      var resource = ResourceLoader.Load(scenePath, "", ResourceLoader.CacheMode.IgnoreDeep);
      if (resource is not PackedScene packed) {
        resource?.Dispose();
        bake.Errors.Add($"{scenePath}: does not load as a scene; it is not baked.");
        return bake;
      }
      var lists = new List<QuantumComponentList>();
      using (packed) {
        var sceneRoot = packed.Instantiate();
        if (sceneRoot == null) {
          bake.Errors.Add($"{scenePath}: cannot be instantiated; it is not baked.");
          return bake;
        }
        try {
          ReadRootView(sceneRoot, bake);
          var maps = OwnNodes(sceneRoot).OfType<QuantumMap>().ToList();
          var rootPrototype = PrototypeBaker.RootPrototype(sceneRoot);
          if (maps.Count > 0 && rootPrototype != null) {
            bake.Errors.Add($"{scenePath}: the scene has a QuantumMap '{PathOf(sceneRoot, maps[0])}' and a root prototype node, the QuantumEntityPrototype "
              + $"'{PathOf(sceneRoot, rootPrototype)}' under the scene root; a scene is a level or an entity prototype scene. Put the level's entities "
              + "under their own nodes, or the entity into its own scene. The scene is not baked.");
          } else {
            ReadLevel(sceneRoot, maps, bake);
            ReadEntityPrototype(sceneRoot, rootPrototype, bake);
          }
        } finally {
          lists = PrototypeBaker.ComponentLists(sceneRoot);
          sceneRoot.Free();
        }
      }
      // Every list is the load's own; disposed once the scene that held it is freed, so its finalizer has nothing to do.
      foreach (var list in lists) {
        list.Dispose();
      }
      return bake;
    }

    /// <summary>
    /// Applies <paramref name="bakes"/> (in path order) to the index under <paramref name="root"/>. The bake is applied
    /// as a whole: the scenes without errors whose GUIDs are their own (<see cref="Accept"/>) write their outputs; then
    /// the records of these scenes and of the scenes no longer baked are removed, the accepted scenes are recorded, and
    /// the outputs no record claims any more are deleted. Removing every old record before adding a new one lets a GUID
    /// move between two scenes of the bake. The index is saved when the baker's sections changed and its Assets section
    /// is rebuilt. The bake stamps of the recorded scenes are saved per machine when they changed, once the index needs
    /// no save or was saved, so a scene is never fresh on this machine while the index lacks its bake. Records that are
    /// no scene path under the root (<see cref="SkippedScenes"/>) are kept as they are. Errors: the skipped records, then
    /// the scenes' read errors, each in path order, then the identity and write errors. Warnings: the scenes' read
    /// warnings, in path order.
    /// </summary>
    internal static QuantumBakeResult Apply(string root, IReadOnlyList<QuantumSceneBake> bakes, IReadOnlyList<string> tresFiles, bool deleteOrphans, Stopwatch watch) {
      var errors = new List<string>();
      var warnings = bakes.SelectMany(b => b.Warnings).ToList();
      var baked = new List<string>();
      var removed = new List<string>();
      var written = new List<string>();
      var deleted = new List<string>();
      var indexPath = root + QuantumAssetIndexBuilder.IndexFile;
      var indexExisted = Godot.FileAccess.FileExists(indexPath);
      bool indexSaved;
      using (var index = QuantumAssetIndexBuilder.LoadIndex(indexPath, errors, out var readable)) {
        var records = ReadRecords(index);
        var oldStamps = QuantumBakeTimes.Load(root);
        var views = ReadViews(index);
        var maps = ReadMaps(index);
        var skipped = SkippedScenes(root, records, views);
        foreach (var scene in skipped.OrderBy(s => s, StringComparer.Ordinal)) {
          errors.Add($"{scene}: the asset index records this path as a scene, but it is not a .tscn or .scn file under {root}; "
            + $"it is skipped, never read. Restore {indexPath} from version control, or delete it and bake all scenes.");
        }

        foreach (var bake in bakes) {
          errors.AddRange(bake.Errors);
        }
        var unrecorded = new HashSet<string>(bakes.Where(b => b.Errors.Count == 0 && !b.IsRecorded).Select(b => b.ScenePath), StringComparer.Ordinal);
        var oldOwners = OldOwners(records, views, unrecorded, skipped);
        var accepted = Accept(bakes.Where(b => b.Errors.Count == 0 && b.IsRecorded).ToList(), oldOwners, errors);
        // A scene whose outputs cannot be written keeps its record, which may hold a GUID another accepted scene took.
        var unwritten = new List<QuantumSceneBake>();
        foreach (var bake in accepted) {
          if (!WriteOutputs(root, bake, written, errors)) {
            unwritten.Add(bake);
          }
        }
        if (unwritten.Count > 0) {
          accepted = Accept(accepted.Except(unwritten).ToList(), oldOwners, errors);
        }

        var acceptedSet = new HashSet<QuantumSceneBake>(accepted);
        var dropped = new List<long>();
        foreach (var bake in bakes) {
          var scene = bake.ScenePath;
          if (unrecorded.Contains(scene)) {
            if (records.ContainsKey(scene) || views.Any(v => v.Scene == scene)) {
              dropped.AddRange(RemoveScene(scene, records, views, maps));
              removed.Add(scene);
            }
          } else if (acceptedSet.Contains(bake)) {
            dropped.AddRange(RemoveScene(scene, records, views, maps));
            // A deleted scene whose record or views list one of this scene's GUIDs gives them up now, so no GUID is
            // listed twice (the original of a copied scene that was deleted afterwards).
            foreach (var deletedScene in DeletedOwners(bake, records, views, skipped)) {
              dropped.AddRange(RemoveScene(deletedScene, records, views, maps));
              removed.Add(deletedScene);
            }
          }
        }
        foreach (var bake in accepted) {
          records.Add(bake.ScenePath, (bake.PixelsPerUnit, bake.Outputs.Select(o => o.Guid).ToArray()));
          views.AddRange(bake.Views.Select(v => (bake.ScenePath, v)));
          if (bake.MapEntityViews.Count > 0 || bake.StaticLinks.Count > 0) {
            maps.Add((bake.MapGuid, bake.MapEntityViews.ToArray(), bake.StaticLinks.ToArray()));
          }
          baked.Add(bake.ScenePath);
        }
        DeleteOutputs(root, dropped, records, deleted, errors);

        if (deleteOrphans) {
          DeleteOrphans(root, records, deleted, errors);
        }

        var before = BakerSections(index);
        WriteSections(index, records, views, maps);
        // An unreadable index is written again at once, so the rebuild below does not report it a second time.
        var after = BakerSections(index);
        var changed = (!readable && indexExisted) || !before.Select((section, i) => StructuralComparisons.StructuralEqualityComparer.Equals(section, after[i])).All(equal => equal);
        indexSaved = changed && QuantumAssetIndexBuilder.SaveIndex(index, indexPath, errors);
        if (!changed || indexSaved) {
          SaveBakeTimes(root, oldStamps, accepted, records, errors);
        }
      }

      var files = tresFiles.Concat(written).Except(deleted, StringComparer.Ordinal).Distinct(StringComparer.Ordinal).ToList();
      var rebuild = QuantumAssetIndexBuilder.Rebuild(root, files);
      errors.AddRange(rebuild.Errors);
      return new QuantumBakeResult(errors, warnings, baked, removed, written, deleted, indexSaved || rebuild.Written, rebuild.AssetCount, watch.Elapsed);
    }

    /// <summary>
    /// The root view of a scene: the root node when it is a view, otherwise its one direct child that is. Another view
    /// under a root view is a nested member's (M2). Two root views, an invalid GUID or an unknown bind behaviour are
    /// errors.
    /// </summary>
    static void ReadRootView(Node sceneRoot, QuantumSceneBake bake) {
      Node view = null;
      if (IsView(sceneRoot)) {
        view = sceneRoot;
      } else {
        for (int i = 0, count = sceneRoot.GetChildCount(); i < count; ++i) {
          var child = sceneRoot.GetChild(i);
          if (!IsView(child)) {
            continue;
          }
          if (view != null) {
            bake.Errors.Add($"{bake.ScenePath}: the scene root has two QuantumEntityView children, '{view.Name}' and '{child.Name}'; a view scene has one root view. The scene is not baked.");
            return;
          }
          view = child;
        }
      }
      if (view == null) {
        return;
      }

      string path;
      using (var nodePath = sceneRoot.GetPathTo(view)) {
        path = nodePath.ToString();
      }
      var guid = view.Get(QuantumEntityView.PropertyName.ViewGuid).AsInt64();
      if (!IsValidGuid(guid)) {
        bake.Errors.Add($"{bake.ScenePath}: the QuantumEntityView '{path}' has no valid GUID ({guid.ToString(CultureInfo.InvariantCulture)}); open the scene in the editor and save it, which gives the view a GUID. The scene is not baked.");
        return;
      }
      var bindBehaviour = view.Get(QuantumEntityView.PropertyName.BindBehaviour).AsInt32();
      if (!Enum.IsDefined(typeof(EntityViewBindBehaviour), bindBehaviour)) {
        bake.Errors.Add($"{bake.ScenePath}: the QuantumEntityView '{path}' has the unknown BindBehaviour {bindBehaviour.ToString(CultureInfo.InvariantCulture)}. The scene is not baked.");
        return;
      }
      bake.IsRecorded = true;
      bake.Views.Add(new QuantumBakedView(guid, path, Array.Empty<string>(), (EntityViewBindBehaviour)bindBehaviour));
    }

    /// <summary>
    /// The level of a scene: the <see cref="QuantumMap"/> node it owns (<see cref="OwnNodes"/>; <paramref name="maps"/>),
    /// if any. It gives a <c>Map</c> output with the map's GUID, its settings (<see cref="QuantumMap.Apply"/>), the
    /// scene's statics (<see cref="StaticsBaker"/>) and its map entities (<see cref="PrototypeBaker"/>, whose view paths
    /// become <see cref="QuantumSceneBake.MapEntityViews"/>), converted with <see cref="QuantumSceneBake.PixelsPerUnit"/>,
    /// and with mesh statics a <c>BinaryData</c> output with the serialized triangles, which the map references, as
    /// Unity's <c>BakeMeshes</c> does. Two map nodes, an invalid GUID and every error of the statics and the map
    /// entities are errors.
    /// </summary>
    static void ReadLevel(Node sceneRoot, List<QuantumMap> maps, QuantumSceneBake bake) {
      if (maps.Count == 0) {
        return;
      }
      var scene = bake.ScenePath;
      if (maps.Count > 1) {
        bake.Errors.Add($"{scene}: the scene has {maps.Count.ToString(CultureInfo.InvariantCulture)} QuantumMap nodes, "
          + $"{string.Join(", ", maps.Select(m => $"'{PathOf(sceneRoot, m)}'"))}; a level has one. The scene is not baked.");
        return;
      }
      var node = maps[0];
      var path = PathOf(sceneRoot, node);
      if (!IsValidGuid(node.MapGuid)) {
        bake.Errors.Add($"{scene}: the QuantumMap '{path}' has no valid MapGuid ({node.MapGuid.ToString(CultureInfo.InvariantCulture)}); "
          + "open the scene in the editor and save it, which gives the map its GUIDs. The scene is not baked.");
        return;
      }

      var mapAsset = QuantumAsset.Create(typeof(Map));
      mapAsset.Guid = node.MapGuid;
      var map = (Map)mapAsset.Object;
      node.Apply(map);
      var errors = new List<string>();
      StaticsBaker.Bake(scene, sceneRoot, node, node.StaticBakeMode, FP.FromRaw(bake.PixelsPerUnit), map, bake.StaticLinks, errors);
      PrototypeBaker.BakeMapEntities(scene, sceneRoot, node, FP.FromRaw(bake.PixelsPerUnit), map, bake.MapEntityViews, errors, bake.Warnings);
      if (errors.Count == 0 && map.CollidersManagedTriangles.Count > 0 && !IsValidGuid(node.MeshDataGuid)) {
        errors.Add($"{scene}: the QuantumMap '{path}' has no valid MeshDataGuid ({node.MeshDataGuid.ToString(CultureInfo.InvariantCulture)}), "
          + "which the level's mesh statics need; open the scene in the editor and save it, which gives the map its GUIDs. The scene is not baked.");
      }
      if (errors.Count > 0) {
        mapAsset.Dispose();
        bake.Errors.AddRange(errors);
        return;
      }
      bake.IsRecorded = true;
      bake.Outputs.Add(mapAsset);
      bake.MapGuid = node.MapGuid;
      if (map.CollidersManagedTriangles.Count == 0) {
        return;
      }
      var meshData = QuantumAsset.Create(typeof(BinaryData));
      meshData.Guid = node.MeshDataGuid;
      var stream = new ByteStream(new byte[map.GetStaticColliderTrianglesSerializedSize(isWriting: true)]);
      map.SerializeStaticColliderTriangles(stream, true);
      ((BinaryData)meshData.Object).SetData(stream.ToArray(), false);
      map.StaticColliders3DTrianglesData = new AssetRef<BinaryData>(new AssetGuid(node.MeshDataGuid));
      bake.Outputs.Add(meshData);
    }

    /// <summary>
    /// The entity prototype of a scene whose root has the prototype node <paramref name="rootPrototype"/> (none when null): an
    /// <c>EntityPrototype</c> output with its <see cref="QuantumEntityPrototype.PrototypeGuid"/>, the root as
    /// <c>Container</c> and the other prototype nodes as <c>Nested</c> (<see cref="PrototypeBaker"/>); the nested
    /// members' view paths become the <c>Nested</c> paths of the scene's view entry. An invalid GUID and every error of
    /// the entities are errors.
    /// </summary>
    static void ReadEntityPrototype(Node sceneRoot, QuantumEntityPrototype rootPrototype, QuantumSceneBake bake) {
      if (rootPrototype == null) {
        return;
      }
      var scene = bake.ScenePath;
      var guid = rootPrototype.PrototypeGuid;
      if (!IsValidGuid(guid)) {
        bake.Errors.Add($"{scene}: the root prototype node, the QuantumEntityPrototype '{PathOf(sceneRoot, rootPrototype)}', has no valid PrototypeGuid "
          + $"({guid.ToString(CultureInfo.InvariantCulture)}); open the scene in the editor and save it, which gives the root prototype node its GUID. "
          + "The scene is not baked.");
        return;
      }
      var asset = QuantumAsset.Create(typeof(EntityPrototype));
      asset.Guid = guid;
      var nestedViews = new List<string>();
      var errors = new List<string>();
      PrototypeBaker.BakeEntityPrototype(scene, sceneRoot, rootPrototype, FP.FromRaw(bake.PixelsPerUnit), (EntityPrototype)asset.Object, nestedViews, errors, bake.Warnings);
      if (errors.Count > 0) {
        asset.Dispose();
        bake.Errors.AddRange(errors);
        return;
      }
      bake.IsRecorded = true;
      bake.Outputs.Add(asset);
      if (bake.Views.Count == 1) {
        var view = bake.Views[0];
        bake.Views[0] = new QuantumBakedView(view.Guid, view.Root, nestedViews.ToArray(), view.BindBehaviour);
      }
    }

    /// <summary>
    /// The nodes of the scene <paramref name="sceneRoot"/>, in tree order: the root and the nodes it owns that are not the
    /// root of an instanced scene. The nodes of an instanced scene belong to that scene's file.
    /// </summary>
    static IEnumerable<Node> OwnNodes(Node sceneRoot) {
      var pending = new Stack<Node>();
      pending.Push(sceneRoot);
      while (pending.Count > 0) {
        var node = pending.Pop();
        if (node == sceneRoot || (node.Owner == sceneRoot && string.IsNullOrEmpty(node.SceneFilePath))) {
          yield return node;
        }
        for (var i = node.GetChildCount() - 1; i >= 0; --i) {
          pending.Push(node.GetChild(i));
        }
      }
    }

    static string PathOf(Node sceneRoot, Node node) {
      using var path = sceneRoot.GetPathTo(node);
      return path.ToString();
    }

    /// <summary>
    /// The scene paths the index's records and views list that are no scene path under <paramref name="root"/>
    /// (<see cref="IsScenePathUnder"/>). The bake reports them and keeps them as they are, without reading or stat'ing them.
    /// </summary>
    static HashSet<string> SkippedScenes(string root, SortedDictionary<string, (long PixelsPerUnit, long[] Outputs)> records,
      List<(string Scene, QuantumBakedView View)> views) {
      return new HashSet<string>(records.Keys.Concat(views.Select(v => v.Scene)).Where(scene => !IsScenePathUnder(root, scene)), StringComparer.Ordinal);
    }

    /// <summary>
    /// The GUIDs the index lists for scenes whose file exists and for <paramref name="skipped"/> scenes (claimed
    /// unchecked, so no GUID is listed twice), other than <paramref name="unrecorded"/> (the scenes of the bake that lose
    /// their record), with their scene: record outputs first, then views, each in path order.
    /// </summary>
    static List<(long Guid, string Scene)> OldOwners(SortedDictionary<string, (long PixelsPerUnit, long[] Outputs)> records,
      List<(string Scene, QuantumBakedView View)> views, HashSet<string> unrecorded, HashSet<string> skipped) {
      var exists = new Dictionary<string, bool>(StringComparer.Ordinal);
      bool Claims(string scene) {
        if (!exists.TryGetValue(scene, out var claims)) {
          claims = !unrecorded.Contains(scene) && (skipped.Contains(scene) || SceneFileExists(scene));
          exists.Add(scene, claims);
        }
        return claims;
      }
      return records.Where(r => Claims(r.Key)).SelectMany(r => r.Value.Outputs.Select(guid => (guid, r.Key)))
        .Concat(views.Where(v => Claims(v.Scene)).Select(v => (v.View.Guid, v.Scene)))
        .ToList();
    }

    /// <summary>
    /// The scenes of <paramref name="candidates"/> (in path order) whose GUIDs are their own. A candidate is compared with
    /// what was just read from the other candidates and with <paramref name="oldOwners"/> of the scenes that are not
    /// candidates: scenes outside the bake and scenes whose bake failed keep their records. A candidate with a conflict
    /// fails and keeps its record, which then counts against the others, so the check repeats until none fails. Two
    /// candidates that read the same GUID both fail, whichever had it before.
    /// </summary>
    static List<QuantumSceneBake> Accept(List<QuantumSceneBake> candidates, List<(long Guid, string Scene)> oldOwners, List<string> errors) {
      var accepted = candidates;
      while (true) {
        var owners = new Dictionary<long, List<string>>();
        void Add(long guid, string scene) {
          if (!owners.TryGetValue(guid, out var scenes)) {
            owners.Add(guid, scenes = new List<string>());
          }
          if (!scenes.Contains(scene, StringComparer.Ordinal)) {
            scenes.Add(scene);
          }
        }
        var fresh = new HashSet<string>(StringComparer.Ordinal);
        foreach (var bake in accepted) {
          fresh.Add(bake.ScenePath);
          foreach (var guid in bake.Views.Select(v => v.Guid).Concat(bake.Outputs.Select(o => o.Guid))) {
            Add(guid, bake.ScenePath);
          }
        }
        foreach (var (guid, scene) in oldOwners) {
          if (!fresh.Contains(scene)) {
            Add(guid, scene);
          }
        }

        var kept = new List<QuantumSceneBake>();
        foreach (var bake in accepted) {
          if (CheckIdentity(bake, owners, errors)) {
            kept.Add(bake);
          }
        }
        if (kept.Count == accepted.Count) {
          return kept;
        }
        accepted = kept;
      }
    }

    /// <summary>
    /// Whether every GUID of <paramref name="bake"/> (views and outputs) is its own: none is listed twice in it, and none
    /// is listed by another scene in <paramref name="owners"/>. Each conflict is an error naming both scenes.
    /// </summary>
    static bool CheckIdentity(QuantumSceneBake bake, Dictionary<long, List<string>> owners, List<string> errors) {
      var scene = bake.ScenePath;
      var guids = bake.Views.Select(v => (v.Guid, Source: $"the QuantumEntityView '{v.Root}'"))
        .Concat(bake.Outputs.Select(o => (o.Guid, Source: $"its {o.Object?.GetType().Name ?? o.AssetType} output")));
      var own = new HashSet<long>();
      var valid = true;
      foreach (var (guid, source) in guids) {
        var text = new AssetGuid(guid).ToString(false);
        if (!own.Add(guid)) {
          errors.Add($"{scene}: the GUID {text} of {source} is used twice in the scene. The scene is not baked.");
          valid = false;
        } else if (owners.TryGetValue(guid, out var scenes) && scenes.Find(s => s != scene) is { } other) {
          errors.Add($"{scene}: the GUID {text} of {source} is already used by {other}; press \"New\" on that GUID in one of the two scenes and save it. The scene is not baked.");
          valid = false;
        }
      }
      return valid;
    }

    /// <summary>Writes every output of <paramref name="bake"/>; false when one cannot be written.</summary>
    static bool WriteOutputs(string root, QuantumSceneBake bake, List<string> written, List<string> errors) {
      var success = true;
      foreach (var output in bake.Outputs) {
        success &= WriteOutput(OutputPath(root, output.Guid), output, written, errors);
      }
      return success;
    }

    /// <summary>
    /// The other recorded scenes whose file is gone and whose record or views list a GUID of <paramref name="bake"/>;
    /// never a <paramref name="skipped"/> scene.
    /// </summary>
    static List<string> DeletedOwners(QuantumSceneBake bake, SortedDictionary<string, (long PixelsPerUnit, long[] Outputs)> records,
      List<(string Scene, QuantumBakedView View)> views, HashSet<string> skipped) {
      var guids = new HashSet<long>(bake.Views.Select(v => v.Guid).Concat(bake.Outputs.Select(o => o.Guid)));
      return records.Where(r => r.Value.Outputs.Any(guids.Contains)).Select(r => r.Key)
        .Concat(views.Where(v => guids.Contains(v.View.Guid)).Select(v => v.Scene))
        .Where(other => other != bake.ScenePath && !skipped.Contains(other) && !SceneFileExists(other))
        .Distinct(StringComparer.Ordinal)
        .OrderBy(other => other, StringComparer.Ordinal)
        .ToList();
    }

    /// <summary>
    /// Writes <paramref name="asset"/> to <paramref name="path"/> unless the file already holds the same type, GUID and
    /// values, so an unchanged output keeps its bytes and modification time. The asset first gets the default objects a
    /// load gives it (<see cref="AssetPropertyCodec.CreateMissingObjects"/>, DEC-090), such as the polygon data of a 2D
    /// static that is no polygon, so it stores what the file loads as and an unchanged output compares equal.
    /// </summary>
    static bool WriteOutput(string path, QuantumAsset asset, List<string> written, List<string> errors) {
      AssetPropertyCodec.CreateMissingObjects(asset.Object);
      if (Godot.FileAccess.FileExists(path)) {
        var existing = ResourceLoader.Load(path, "", ResourceLoader.CacheMode.Ignore);
        try {
          if (existing is QuantumAsset existingAsset && StoredValues(existingAsset).SequenceEqual(StoredValues(asset))) {
            return true;
          }
        } finally {
          existing?.Dispose();
        }
      }
      DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
      var result = ResourceSaver.Save(asset, path);
      if (result != Error.Ok) {
        errors.Add($"{path}: cannot be written ({result}).");
        return false;
      }
      written.Add(path);
      return true;
    }

    /// <summary>What a <see cref="QuantumAsset"/> stores: its type, its GUID and each codec property as Godot writes it.</summary>
    static List<(string Name, string Value)> StoredValues(QuantumAsset asset) {
      var values = new List<(string, string)> {
        (nameof(QuantumAsset.AssetType), asset.AssetType),
        (nameof(QuantumAsset.Guid), asset.Guid.ToString(CultureInfo.InvariantCulture)),
      };
      var properties = asset._GetPropertyList();
      foreach (var property in properties) {
        using (property) {
          var name = property["name"].AsString();
          values.Add((name, GD.VarToStr(asset._Get(name))));
        }
      }
      return values;
    }

    /// <summary>Deletes the output files of <paramref name="outputs"/> that no record claims any more.</summary>
    static void DeleteOutputs(string root, IEnumerable<long> outputs, SortedDictionary<string, (long PixelsPerUnit, long[] Outputs)> records,
      List<string> deleted, List<string> errors) {
      foreach (var guid in outputs) {
        if (!records.Values.Any(r => r.Outputs.Contains(guid))) {
          DeleteFile(OutputPath(root, guid), deleted, errors);
        }
      }
    }

    /// <summary>Deletes every <c>.tres</c> file directly in the baked folder whose name is not the GUID of a recorded output.</summary>
    static void DeleteOrphans(string root, SortedDictionary<string, (long PixelsPerUnit, long[] Outputs)> records,
      List<string> deleted, List<string> errors) {
      var folder = root + QuantumAssetIndexBuilder.BakedFolder;
      var directory = ProjectSettings.GlobalizePath(folder);
      if (!Directory.Exists(directory)) {
        return;
      }
      var claimed = new HashSet<string>(records.Values.SelectMany(r => r.Outputs).Select(g => OutputPath(root, g)), StringComparer.Ordinal);
      foreach (var file in Directory.EnumerateFiles(directory, "*.tres").Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal)) {
        var path = folder + file;
        if (!claimed.Contains(path)) {
          DeleteFile(path, deleted, errors);
        }
      }
    }

    static void DeleteFile(string path, List<string> deleted, List<string> errors) {
      var file = ProjectSettings.GlobalizePath(path);
      if (!File.Exists(file)) {
        return;
      }
      try {
        File.Delete(file);
        deleted.Add(path);
      } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
        errors.Add($"{path}: cannot be deleted ({e.Message}).");
      }
    }

    /// <summary>
    /// Saves the bake stamps of the scenes <paramref name="records"/> lists: those of <paramref name="accepted"/> as just
    /// read, with the MVID of the gameplay assembly loaded now when the scene has outputs, the others' from
    /// <paramref name="oldStamps"/>; written only when they differ from <paramref name="oldStamps"/>.
    /// </summary>
    static void SaveBakeTimes(string root, SortedDictionary<string, QuantumBakeStamp> oldStamps, List<QuantumSceneBake> accepted,
      SortedDictionary<string, (long PixelsPerUnit, long[] Outputs)> records, List<string> errors) {
      var stamps = new SortedDictionary<string, QuantumBakeStamp>(StringComparer.Ordinal);
      foreach (var scene in records.Keys) {
        if (oldStamps.TryGetValue(scene, out var stamp)) {
          stamps.Add(scene, stamp);
        }
      }
      var gameplayMvid = QuantumBakeTimes.GameplayMvid;
      foreach (var bake in accepted) {
        stamps[bake.ScenePath] = new QuantumBakeStamp(bake.BakeTime, bake.Outputs.Count > 0 ? gameplayMvid : null);
      }
      if (!stamps.SequenceEqual(oldStamps)) {
        QuantumBakeTimes.Save(root, stamps, errors);
      }
    }

    /// <summary>Removes a scene's record, its views and the map entity views of its outputs, and returns the outputs.</summary>
    static long[] RemoveScene(string scene, SortedDictionary<string, (long PixelsPerUnit, long[] Outputs)> records,
      List<(string Scene, QuantumBakedView View)> views, List<(long Map, string[] Views, QuantumStaticLink[] Statics)> maps) {
      var outputs = records.TryGetValue(scene, out var record) ? record.Outputs : Array.Empty<long>();
      records.Remove(scene);
      views.RemoveAll(v => v.Scene == scene);
      maps.RemoveAll(m => outputs.Contains(m.Map));
      return outputs;
    }

    /// <summary>
    /// Whether the scene file <paramref name="path"/> (<c>res://</c> or <c>user://</c>) exists with every name below the
    /// root spelled as the directory listing spells it. <c>FileAccess.FileExists</c> ignores case where the file system
    /// does (Windows), so after a rename that changes only the case of a name the old path would still read as the
    /// scene, under two paths. The folders above the root are not compared (the project folder is spelled as Godot was
    /// started), nor is a path without a root.
    /// </summary>
    static bool SceneFileExists(string path) {
      if (!File.Exists(ProjectSettings.GlobalizePath(path))) {
        return false;
      }
      var scheme = path.IndexOf("://", StringComparison.Ordinal);
      if (scheme < 0) {
        return true;
      }
      var rootLength = scheme + "://".Length;
      var directory = new DirectoryInfo(ProjectSettings.GlobalizePath(path[..rootLength]));
      var names = path[rootLength..].Split('/', StringSplitOptions.RemoveEmptyEntries);
      for (var i = 0; i < names.Length; ++i) {
        var name = names[i];
        // A lookup by name finds the entry in any case (and may match a short 8.3 name); its real name must be equal.
        if (i < names.Length - 1) {
          directory = directory.EnumerateDirectories(name).FirstOrDefault(d => string.Equals(d.Name, name, StringComparison.Ordinal));
          if (directory == null) {
            return false;
          }
        } else if (!directory.EnumerateFiles(name).Any(f => string.Equals(f.Name, name, StringComparison.Ordinal))) {
          return false;
        }
      }
      return true;
    }

    /// <summary>
    /// The newest modification time of <paramref name="path"/> and its dependencies, followed recursively;
    /// <paramref name="missing"/> is the first dependency that does not exist, or null.
    /// </summary>
    static long NewestModifiedTime(string path, out string missing) {
      missing = null;
      var newest = 0L;
      var visited = new HashSet<string>(StringComparer.Ordinal);
      var pending = new Stack<string>();
      pending.Push(path);
      while (pending.Count > 0) {
        var file = pending.Pop();
        if (!visited.Add(file)) {
          continue;
        }
        if (!Godot.FileAccess.FileExists(file)) {
          missing ??= file;
          continue;
        }
        newest = Math.Max(newest, (long)Godot.FileAccess.GetModifiedTime(file));
        foreach (var dependency in ResourceLoader.GetDependencies(file)) {
          var dependencyPath = DependencyPath(dependency);
          if (!string.IsNullOrEmpty(dependencyPath)) {
            pending.Push(dependencyPath);
          }
        }
      }
      return newest;
    }

    /// <summary>
    /// The path of one entry of <c>ResourceLoader.GetDependencies</c>: a path, or <c>uid::::fallback path</c>, where the
    /// UID wins when Godot knows it.
    /// </summary>
    static string DependencyPath(string dependency) {
      var parts = dependency.Split("::");
      if (parts.Length == 1) {
        return parts[0];
      }
      if (parts[0].StartsWith("uid://", StringComparison.Ordinal)) {
        var id = ResourceUid.TextToId(parts[0]);
        if (id != ResourceUid.InvalidId && ResourceUid.HasId(id)) {
          return ResourceUid.GetIdPath(id);
        }
      }
      return parts[^1];
    }

    /// <summary>
    /// Whether <paramref name="node"/>'s script is <see cref="QuantumEntityView"/> or derives from it. A node whose C#
    /// script runs (every script in a game, a tool script in the editor) is its script's instance, so its class answers
    /// and no script wrapper is made: Godot .NET gives every C# caller the same wrapper of a script, so disposing one
    /// would break game code that holds it, and leaving one to the GC can make it the script's last owner. Only in the
    /// editor is a node's object not its script's instance while it has a C# script (a placeholder of a script that is
    /// not a tool script) or a GDScript: there the script and its base scripts are read. A C# script has no native owner
    /// (Godot's script bridge keeps it by pointer), so its wrapper is disposed: once a bake frees its scene, the wrapper
    /// could be the script's last owner, and a script whose wrapper the GC collected crashes the next object created with
    /// it (X008, X019). A GDScript is owned by Godot's GDScript cache in any cache mode, so its wrapper is never the last
    /// owner and is left to whoever else holds it (S002:
    /// <c>docs/known-godot-issues/godot-dotnet-collected-wrapper-reload-crash.md</c>).
    /// </summary>
    internal static bool IsView(Node node) {
      if (node is QuantumEntityView) {
        return true;
      }
      if (!Engine.IsEditorHint() || IsScriptInstance(node)) {
        return false;
      }
      using var value = node.GetScript();
      var script = value.As<Script>();
      while (script != null) {
        var isView = script.ResourcePath == ViewScriptPath;
        var baseScript = isView ? null : script.GetBaseScript();
        if (script is CSharpScript) {
          script.Dispose();
        }
        if (isView) {
          return true;
        }
        script = baseScript;
      }
      return false;
    }

    /// <summary>
    /// Whether <paramref name="node"/>'s C# object is the instance of its C# script, not a wrapper of Godot's own class:
    /// every C# script class carries the <see cref="ScriptPathAttribute"/> Godot's source generator gives it.
    /// </summary>
    static bool IsScriptInstance(Node node) {
      return node.GetType().IsDefined(typeof(ScriptPathAttribute), inherit: false);
    }

    internal static bool IsValidGuid(long guid) {
      return new AssetGuid(guid).IsValid && (guid & AssetGuid.ReservedBits) == 0;
    }

    /// <summary>The recorded scene paths under <paramref name="root"/> (<see cref="IsScenePathUnder"/>); the bake reports the others.</summary>
    static List<string> RecordedScenes(string root) {
      using var index = QuantumAssetIndexBuilder.LoadIndex(root + QuantumAssetIndexBuilder.IndexFile, new List<string>(), out _);
      return index.ScenePaths.Where(scene => IsScenePathUnder(root, scene)).ToList();
    }

    static SortedDictionary<string, (long PixelsPerUnit, long[] Outputs)> ReadRecords(QuantumAssetIndex index) {
      var records = new SortedDictionary<string, (long, long[])>(StringComparer.Ordinal);
      for (int i = 0, start = 0; i < index.ScenePaths.Length; start += index.SceneOutputCounts[i], ++i) {
        // A scene listed twice (a bad merge) keeps its first record.
        records.TryAdd(index.ScenePaths[i], (index.ScenePixelsPerUnit[i], index.SceneOutputs.AsSpan(start, index.SceneOutputCounts[i]).ToArray()));
      }
      return records;
    }

    static List<(string Scene, QuantumBakedView View)> ReadViews(QuantumAssetIndex index) {
      var views = new List<(string, QuantumBakedView)>();
      for (int i = 0, start = 0; i < index.ViewGuids.Length; start += index.ViewNestedCounts[i], ++i) {
        var nested = index.ViewNested.AsSpan(start, index.ViewNestedCounts[i]).ToArray();
        views.Add((index.ViewScenes[i], new QuantumBakedView(index.ViewGuids[i], index.ViewRoots[i], nested, (EntityViewBindBehaviour)index.ViewBindBehaviours[i])));
      }
      return views;
    }

    /// <summary>
    /// The baker's per-map data in <paramref name="index"/>: each map's entity views and static links, from the Map entity
    /// views and Static links sections; a map one section does not list has none of its kind there.
    /// </summary>
    static List<(long Map, string[] Views, QuantumStaticLink[] Statics)> ReadMaps(QuantumAssetIndex index) {
      var views = new Dictionary<long, string[]>();
      for (int i = 0, start = 0; i < index.MapGuids.Length; start += index.MapEntityViewCounts[i], ++i) {
        // A map listed twice (a bad merge) keeps its first entry.
        views.TryAdd(index.MapGuids[i], index.MapEntityViews.AsSpan(start, index.MapEntityViewCounts[i]).ToArray());
      }
      var statics = new Dictionary<long, List<QuantumStaticLink>>();
      for (var i = 0; i < index.StaticLinkMaps.Length; ++i) {
        if (!statics.TryGetValue(index.StaticLinkMaps[i], out var links)) {
          statics.Add(index.StaticLinkMaps[i], links = new List<QuantumStaticLink>());
        }
        links.Add(new QuantumStaticLink(index.StaticLinkMarkers[i], index.StaticLinkFirsts[i], index.StaticLinkCounts[i]));
      }
      return views.Keys.Union(statics.Keys)
        .Select(map => (map, views.GetValueOrDefault(map, Array.Empty<string>()),
          statics.TryGetValue(map, out var links) ? links.ToArray() : Array.Empty<QuantumStaticLink>()))
        .ToList();
    }

    /// <summary>
    /// Writes the baker's four sections into <paramref name="index"/>: records in path order, views by scene path (in
    /// bake order within a scene), map entity views and static links by map GUID (links in bake order within a map). The
    /// bytes do not depend on the order scenes were baked in.
    /// </summary>
    static void WriteSections(QuantumAssetIndex index, SortedDictionary<string, (long PixelsPerUnit, long[] Outputs)> records,
      List<(string Scene, QuantumBakedView View)> views, List<(long Map, string[] Views, QuantumStaticLink[] Statics)> maps) {
      index.ScenePaths = records.Keys.ToArray();
      index.ScenePixelsPerUnit = records.Values.Select(r => r.PixelsPerUnit).ToArray();
      index.SceneOutputCounts = records.Values.Select(r => r.Outputs.Length).ToArray();
      index.SceneOutputs = records.Values.SelectMany(r => r.Outputs).ToArray();

      var sorted = views.OrderBy(v => v.Scene, StringComparer.Ordinal).ToList();
      index.ViewGuids = sorted.Select(v => v.View.Guid).ToArray();
      index.ViewScenes = sorted.Select(v => v.Scene).ToArray();
      index.ViewRoots = sorted.Select(v => v.View.Root).ToArray();
      index.ViewBindBehaviours = sorted.Select(v => (int)v.View.BindBehaviour).ToArray();
      index.ViewNestedCounts = sorted.Select(v => v.View.Nested.Length).ToArray();
      index.ViewNested = sorted.SelectMany(v => v.View.Nested).ToArray();

      var sortedMaps = maps.OrderBy(m => m.Map).ToList();
      var withViews = sortedMaps.Where(m => m.Views.Length > 0).ToList();
      index.MapGuids = withViews.Select(m => m.Map).ToArray();
      index.MapEntityViewCounts = withViews.Select(m => m.Views.Length).ToArray();
      index.MapEntityViews = withViews.SelectMany(m => m.Views).ToArray();

      var links = sortedMaps.SelectMany(m => m.Statics.Select(link => (m.Map, Link: link))).ToList();
      index.StaticLinkMaps = links.Select(l => l.Map).ToArray();
      index.StaticLinkMarkers = links.Select(l => l.Link.Marker).ToArray();
      index.StaticLinkFirsts = links.Select(l => l.Link.FirstIndex).ToArray();
      index.StaticLinkCounts = links.Select(l => l.Link.IndexCount).ToArray();
    }

    /// <summary>The arrays of the baker's sections of <paramref name="index"/>, to tell whether they changed.</summary>
    static Array[] BakerSections(QuantumAssetIndex index) {
      return new Array[] {
        index.ViewGuids, index.ViewScenes, index.ViewRoots, index.ViewBindBehaviours, index.ViewNestedCounts, index.ViewNested,
        index.MapGuids, index.MapEntityViewCounts, index.MapEntityViews,
        index.StaticLinkMaps, index.StaticLinkMarkers, index.StaticLinkFirsts, index.StaticLinkCounts,
        index.ScenePaths, index.ScenePixelsPerUnit, index.SceneOutputCounts, index.SceneOutputs,
      };
    }

    static void AddSceneFiles(EditorFileSystemDirectory directory, List<string> files) {
      for (var i = 0; i < directory.GetFileCount(); ++i) {
        var file = directory.GetFile(i);
        if (IsSceneFile(file)) {
          files.Add(directory.GetFilePath(i));
        }
      }
      for (var i = 0; i < directory.GetSubdirCount(); ++i) {
        AddSceneFiles(directory.GetSubdir(i), files);
      }
    }
  }
}
#endif
