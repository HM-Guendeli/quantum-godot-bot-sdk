#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using System.IO;
  using System.Linq;
  using Godot;

  /// <summary>
  /// Prepares every export of the game (DEC-056, DEC-057, DEC-111). Before export it bakes the stale scenes and the
  /// pending moves and rebuilds the asset index, as <see cref="QuantumEditorPlugin._Build"/> does before play
  /// (<see cref="QuantumEditorPlugin.BakeBeforeExport"/>). The plain-data index makes no asset file a dependency of
  /// anything, so the plugin adds the index and every file of its Assets section to the export itself, with their bytes
  /// as on disk, whatever the preset's resource filter, and skips Godot's own copy of them (<see cref="_ExportFile"/>):
  /// each is in the export once, as text. It also removes every <see cref="QuantumEntityPrototype"/> node from the
  /// exported scenes (<see cref="_CustomizeScene"/>); they are authoring data that a game never reads and that cost
  /// about 2 µs per stored value per instance (R006 E6). A view that is its own entity node keeps that fact as
  /// metadata. Godot 4.7.2 gives <c>_ExportBegin</c> no way to stop an export, so a failed bake or a missing file is an
  /// error message of the export, which then holds the previous outputs. Added and removed by
  /// <see cref="QuantumEditorPlugin"/>. Editor main thread.
  /// </summary>
  [Tool]
  public partial class QuantumExportPlugin : EditorExportPlugin {
    /// <summary>The plugin's name, also the category of its export messages.</summary>
    internal const string PluginName = "Quantum";

    /// <summary>
    /// The customization hash (<see cref="_GetCustomizationConfigurationHash"/>). Godot keeps customized scenes per hash
    /// and customizes a scene again only when its file changed, so this changes whenever <see cref="StripPrototypes"/>
    /// changes what it does.
    /// </summary>
    internal const ulong CustomizationVersion = 2;

    /// <summary>The project root the game is exported from.</summary>
    const string ProjectRoot = "res://";

    /// <summary>The files this export added (<see cref="AddIndexedFiles"/>); Godot's own copies are skipped.</summary>
    readonly HashSet<string> _addedFiles = new(StringComparer.Ordinal);

    /// <summary>The files the last <see cref="AddIndexedFiles"/> added, the index first, then in index order.</summary>
    internal IReadOnlyList<string> AddedFiles { get; private set; } = Array.Empty<string>();

    public override string _GetName() {
      return PluginName;
    }

    public override void _ExportBegin(string[] features, bool isDebug, string path, uint flags) {
      BeginExport(GetExportPlatform());
    }

    /// <summary>
    /// <see cref="BeginExport(Action{string})"/> with each error added to <paramref name="platform"/>'s export messages.
    /// The platform belongs to the editor's export, and Godot .NET gives every C# caller the same wrapper of it, so it is
    /// not disposed here (DEC-129).
    /// </summary>
    internal void BeginExport(EditorExportPlatform platform) {
      BeginExport(error => platform.AddMessage(EditorExportPlatform.ExportMessageType.Error, PluginName, error));
    }

    /// <summary>
    /// What <see cref="_ExportBegin"/> does: bakes (<see cref="QuantumEditorPlugin.BakeBeforeExport"/>), then adds the
    /// index and the indexed files of the game (<see cref="AddIndexedFiles"/>). Each error is passed to
    /// <paramref name="reportError"/>; the bake's own errors are in the editor's output, as before play.
    /// </summary>
    internal void BeginExport(Action<string> reportError) {
      if (!QuantumEditorPlugin.BakeBeforeExport()) {
        reportError("the bake before export failed (its errors are in the editor's output); the failed scenes are exported "
          + "with their previous outputs. Fix the errors and export again.");
      }
      AddIndexedFiles(ProjectRoot, reportError);
    }

    /// <summary>
    /// Adds the index under <paramref name="root"/> and every file of its Assets section to the export
    /// (<c>AddFile</c>), with their bytes as on disk, and records them in
    /// <see cref="AddedFiles"/>. The index is a project file, so a listed path is added only when it is a <c>.tres</c>
    /// file under <paramref name="root"/> with no name made only of dots and spaces; any other path, an index that does
    /// not load and a file that cannot be read are errors passed to <paramref name="reportError"/>. The index is loaded
    /// past Godot's resource cache and disposed (DEC-095); asset files are read as bytes, never loaded.
    /// </summary>
    internal void AddIndexedFiles(string root, Action<string> reportError) {
      _addedFiles.Clear();
      var added = new List<string>();
      var indexPath = root + QuantumAssetIndexBuilder.IndexFile;
      var files = new List<string> { indexPath };
      using (var index = QuantumAssetIndexBuilder.LoadIndex(indexPath, new List<string>(), out var readable)) {
        if (!readable) {
          reportError($"{indexPath}: the asset index is missing or does not load; the game's assets are not exported. Rebuild the asset index.");
          AddedFiles = added;
          return;
        }
        foreach (var file in index.AssetFiles.Distinct(StringComparer.Ordinal)) {
          if (IsAssetFileUnder(root, file)) {
            files.Add(file);
          } else {
            reportError($"{indexPath}: the asset file '{file}' is not a .tres file under {root}; it is not exported.");
          }
        }
      }
      foreach (var file in files) {
        byte[] bytes;
        try {
          bytes = File.ReadAllBytes(ProjectSettings.GlobalizePath(file));
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
          reportError($"{file}: cannot be read ({e.Message}); it is not exported.");
          continue;
        }
        AddFile(file, bytes, remap: false);
        _addedFiles.Add(file);
        added.Add(file);
      }
      AddedFiles = added;
    }

    /// <summary>Whether this export added <paramref name="path"/>, so Godot's own copy is skipped.</summary>
    internal bool Added(string path) {
      return _addedFiles.Contains(path);
    }

    /// <summary>Skips Godot's own copy of a file the plugin added (<see cref="Added"/>), so it is in the export once.</summary>
    public override void _ExportFile(string path, string type, string[] features) {
      if (Added(path)) {
        Skip();
      }
    }

    public override void _ExportEnd() {
      _addedFiles.Clear();
    }

    public override bool _BeginCustomizeScenes(EditorExportPlatform platform, string[] features) {
      return true;
    }

    public override ulong _GetCustomizationConfigurationHash() {
      return CustomizationVersion;
    }

    /// <summary>
    /// Removes the prototype nodes of the exported scene (<see cref="StripPrototypes"/>) and returns it, or null when it
    /// has none, so Godot keeps it as it is.
    /// </summary>
    public override Node _CustomizeScene(Node scene, string path) {
      return StripPrototypes(scene) > 0 ? scene : null;
    }

    /// <summary>
    /// Removes and frees every <see cref="QuantumEntityPrototype"/> node below <paramref name="sceneRoot"/>, the scene's
    /// own and those of instanced scenes, with everything under it; their embedded component lists go with them. A
    /// prototype node is never the scene root, so a root that is one is left. A view whose prototype node it removes (a
    /// view that is its own entity node) gets the metadata <see cref="QuantumEntityView.EntityNodeMeta"/>, so its
    /// listener scope in the game is the one it has in the editor (DEC-124). Returns the number of nodes removed. The
    /// component lists are left to whoever loaded the scene (Godot, for an export).
    /// </summary>
    internal static int StripPrototypes(Node sceneRoot) {
      var prototypes = new List<Node>();
      var pending = new Stack<Node>();
      pending.Push(sceneRoot);
      while (pending.Count > 0) {
        var node = pending.Pop();
        for (var i = node.GetChildCount() - 1; i >= 0; --i) {
          var child = node.GetChild(i);
          if (child is QuantumEntityPrototype) {
            prototypes.Add(child);
          } else {
            pending.Push(child);
          }
        }
      }
      foreach (var prototype in prototypes) {
        var parent = prototype.GetParent();
        if (QuantumSceneBaker.IsView(parent)) {
          parent.SetMeta(QuantumEntityView.EntityNodeMeta, true);
        }
        parent.RemoveChild(prototype);
        prototype.Free();
      }
      return prototypes.Count;
    }

    /// <summary>
    /// Whether <paramref name="path"/>, read from the index, is a <c>.tres</c> file under <paramref name="root"/> with no
    /// name below the root made only of dots and spaces (<c>..</c>, the forms Windows reads as <c>..</c>, <c>.</c> and
    /// empty names); <c>\</c> counts as a separator, as on Windows.
    /// </summary>
    static bool IsAssetFileUnder(string root, string path) {
      return path.StartsWith(root, StringComparison.Ordinal) && path.EndsWith(".tres", StringComparison.OrdinalIgnoreCase)
        && path[root.Length..].Split('/', '\\').All(name => name.Trim('.', ' ').Length > 0);
    }
  }
}
#endif
