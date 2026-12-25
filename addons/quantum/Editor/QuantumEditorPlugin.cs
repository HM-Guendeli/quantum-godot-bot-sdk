#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using System.Globalization;
  using System.Linq;
  using Godot;

  /// <summary>
  /// The Quantum editor plugin. Registers the editor parts of the addon when the plugin is enabled and removes them
  /// again; the parts arrive with the tasks that build them (codegen, addon upgrade, baking, asset panel). Enabling the
  /// plugin also registers the <see cref="QuantumRuntime"/> autoload in the project settings; disabling it removes it.
  /// "Project → Tools → Quantum" holds "Upgrade Quantum from archive…", "Run Qtn CodeGen",
  /// "Rebuild Asset Index", "Bake Current Scene" and "Bake All Scenes". While the plugin is in the tree,
  /// <see cref="QtnFileWatcher"/> runs <see cref="QtnCodeGen"/> when it loads and after <c>.qtn</c> changes. <see cref="_Build"/> before play runs
  /// <see cref="QtnCodeGen"/>, then <see cref="QuantumSceneBaker"/> on the stale scenes, which rebuilds the asset index;
  /// Godot's C# build has run before it (<see cref="RunQtnCodeGenBeforePlay"/>). A saved scene is baked
  /// (<c>scene_saved</c>); right before a scene is saved, its views, map nodes and root prototype node get GUIDs (<see cref="_ApplyChanges"/>). A recorded
  /// scene that the FileSystem dock moves or renames (<c>files_moved</c>) is baked under its new path by the debounced
  /// rebuild below, or by <see cref="_Build"/> if play comes first. After the editor loads a new game assembly, the stale
  /// scenes are baked once no scene plays (<see cref="ScheduleGameplayRebake"/>): levels and entity prototype scenes baked with other
  /// gameplay types are stale. The asset index is also rebuilt when the plugin loads
  /// and after file system changes, debounced; a missing index is written at the first change signal without waiting.
  /// A bake or codegen run that wrote or deleted files rescans the editor's file system, once the running scan has ended
  /// when one runs (<see cref="RequestRescan"/>).
  /// The inspector editors for FP, GUID and asset reference fields (<see cref="QuantumInspectorPlugin"/>) and the
  /// FileSystem dock's "Create New → Quantum Asset" (<see cref="QuantumAssetCreateMenu"/>) and "Create New → Quantum
  /// Script" (<see cref="QuantumScriptCreateMenu"/>) and "Create New → Quantum Scene", the entity scene templates
  /// (<see cref="QuantumSceneCreateMenu"/>), and the Scene dock's "Quantum → Build Ragdoll" on a skeleton
  /// (<see cref="QuantumRagdollMenu"/>) are added while the plugin
  /// is in the tree, and so is the "Quantum Assets" bottom panel (<see cref="QuantumAssetPanel"/>), which every index
  /// rebuild and bake reported below refreshes with its errors, and the "Quantum State" bottom panel
  /// (<see cref="QuantumStatePanel"/>) with its debugger plugin (<see cref="QuantumStateDebugger"/>), which shows the
  /// state of a running game, and the "Quantum Frame Diff" bottom panel (<see cref="QuantumFrameDiffPanel"/>), which the
  /// same debugger plugin feeds with the frame dumps of a checksum error. <see cref="QuantumExportPlugin"/> prepares every export
  /// while the plugin is in the tree: it bakes before export (<see cref="BakeBeforeExport"/>), adds the indexed files and
  /// strips the prototype nodes. The physics gizmos of entity prototypes are there too: <see cref="EntityPrototypeGizmoPlugin"/>
  /// in 3D, and in 2D <see cref="EntityPrototypeCanvasEditor"/>, to which the plugin forwards its 2D viewport (it handles
  /// entity nodes, <c>Node2D</c>s with a prototype node). Loading the plugin registers the project setting
  /// <see cref="GodotSpace.PixelsPerUnitSetting"/> (default 100), which stays out of <c>project.godot</c> while it has
  /// its default. An editor started with a <c>--quantum-</c> argument (CI, <c>--quantum-codegen</c>,
  /// <c>--quantum-bake</c>) also gets <see cref="QuantumEditorCommandLine"/>, which reports the codegen run at load, bakes
  /// and quits with an exit code. Editor main thread.
  /// </summary>
  [Tool]
  public partial class QuantumEditorPlugin : EditorPlugin, ISerializationListener {
    const string RuntimeAutoloadName = "QuantumRuntime";
    const string RuntimeAutoloadPath = "res://addons/quantum/Runtime/QuantumRuntime.cs";

    /// <summary>The submenu under "Project → Tools".</summary>
    internal const string ToolsMenuName = "Quantum";

    /// <summary>The submenu's codegen entry.</summary>
    internal const string RunQtnCodeGenItem = "Run Qtn CodeGen";

    /// <summary>The submenu's asset index entry.</summary>
    internal const string RebuildAssetIndexItem = "Rebuild Asset Index";

    /// <summary>The submenu's entry that bakes the scene open in the editor.</summary>
    internal const string BakeCurrentSceneItem = "Bake Current Scene";

    /// <summary>The submenu's entry that bakes every scene of the project.</summary>
    internal const string BakeAllScenesItem = "Bake All Scenes";

    /// <summary>The project root that the asset index of the game is built for.</summary>
    const string ProjectRoot = "res://";

    /// <summary>Seconds without a file system change before the asset index is rebuilt.</summary>
    const double AssetIndexDebounceSeconds = 1.0;

    /// <summary>
    /// Seconds after an assembly load before the stale scenes are baked, and between two checks while a scene plays or
    /// the editor scans.
    /// </summary>
    const double GameplayRebakeDelaySeconds = 1.0;

    const int RunQtnCodeGenId = 2;
    const int RebuildAssetIndexId = 3;
    const int BakeCurrentSceneId = 4;
    const int BakeAllScenesId = 5;
    const int UpgradeAddonMenuId = 6;

    PopupMenu _toolsMenu;
    QuantumAddonUpgradeDialog _addonUpgradeDialog;
    Timer _assetIndexTimer;
    Timer _gameplayRebakeTimer;
    QuantumInspectorPlugin _inspectorPlugin;
    QuantumAssetCreateMenu _createMenu;
    QuantumScriptCreateMenu _scriptMenu;
    QuantumRagdollMenu _ragdollMenu;
    QuantumSceneCreateMenu _sceneCreateMenu;
    QtnFileWatcher _qtnWatcher;
    QuantumEditorCommandLine _commandLine;
    QuantumAssetPanel _assetPanel;
    QuantumStatePanel _statePanel;
    QuantumStateDebugger _stateDebugger;
    QuantumFrameDiffPanel _frameDiffPanel;
    QuantumExportPlugin _exportPlugin;
    EntityPrototypeGizmoPlugin _gizmoPlugin;
    EntityPrototypeCanvasEditor _canvasEditor;

    /// <summary>
    /// Whether the forced draw over the 2D viewport is on: Godot keeps the plugin in that list until the plugin is
    /// removed and has no call to leave it, so it is turned on once per plugin object, not on every <see cref="_EnterTree"/>.
    /// </summary>
    bool _forceDrawOverForwarding;

    /// <summary>
    /// The plugin for the static reporters <see cref="RebuildAssetIndex"/>, <see cref="BakeProjectScenes"/> and
    /// <see cref="RunQtnCodeGen"/> (its asset panel and <see cref="RequestRescan"/>); null while the plugin is not in the
    /// tree. An assembly reload resets statics, so <see cref="ISerializationListener.OnAfterDeserialize"/> sets it again.
    /// </summary>
    static QuantumEditorPlugin s_plugin;

    /// <summary>
    /// Whether a bake or the codegen changed files that no scan started after it has found yet
    /// (<see cref="RequestRescan"/>). An instance field, so an assembly reload keeps it.
    /// </summary>
    bool _rescanPending;

    /// <summary>
    /// The files the FileSystem dock moved since the last bake of moved scenes: new path → path before the first of
    /// these moves. <see cref="QuantumSceneBaker.MovedScenes"/> picks the recorded scenes.
    /// </summary>
    readonly Dictionary<string, string> _movedFiles = new(StringComparer.Ordinal);

    /// <summary>Whether a debounced asset index rebuild is waiting for its timer.</summary>
    internal bool AssetIndexRebuildPending => _assetIndexTimer != null && !_assetIndexTimer.IsStopped();

    /// <summary>Whether the bake after an assembly load waits for its timer (<see cref="ScheduleGameplayRebake"/>).</summary>
    internal bool GameplayRebakePending => _gameplayRebakeTimer != null && !_gameplayRebakeTimer.IsStopped();

    /// <summary>Whether a requested rescan waits for the running scan to end (<see cref="RequestRescan"/>).</summary>
    internal bool RescanPending => _rescanPending;

    /// <summary>The <c>.qtn</c> watcher of the game while the plugin is in the tree, else null.</summary>
    internal QtnFileWatcher QtnWatcher => _qtnWatcher;

    /// <summary>The "Quantum Assets" bottom panel while the plugin is in the tree, else null.</summary>
    internal QuantumAssetPanel AssetPanel => _assetPanel;

    /// <summary>The "Quantum State" bottom panel while the plugin is in the tree, else null.</summary>
    internal QuantumStatePanel StatePanel => _statePanel;

    /// <summary>The state panel's debugger plugin while the plugin is in the tree, else null.</summary>
    internal QuantumStateDebugger StateDebugger => _stateDebugger;

    /// <summary>The "Quantum Frame Diff" bottom panel while the plugin is in the tree, else null.</summary>
    internal QuantumFrameDiffPanel FrameDiffPanel => _frameDiffPanel;

    /// <summary>The export plugin while the plugin is in the tree, else null.</summary>
    internal QuantumExportPlugin ExportPlugin => _exportPlugin;

    public override void _EnablePlugin() {
      AddAutoloadSingleton(RuntimeAutoloadName, RuntimeAutoloadPath);
    }

    public override void _DisablePlugin() {
      RemoveAutoloadSingleton(RuntimeAutoloadName);
    }

    public override void _EnterTree() {
      RegisterProjectSettings();
      _addonUpgradeDialog = new QuantumAddonUpgradeDialog();
      EditorInterface.Singleton.GetBaseControl().AddChild(_addonUpgradeDialog);
      _toolsMenu = new PopupMenu();
      _toolsMenu.AddItem("Upgrade Quantum from archive…", UpgradeAddonMenuId);
      _toolsMenu.AddItem(RunQtnCodeGenItem, RunQtnCodeGenId);
      _toolsMenu.AddItem(RebuildAssetIndexItem, RebuildAssetIndexId);
      _toolsMenu.AddItem(BakeCurrentSceneItem, BakeCurrentSceneId);
      _toolsMenu.AddItem(BakeAllScenesItem, BakeAllScenesId);
      _toolsMenu.IdPressed += OnToolsMenuIdPressed;
      AddToolSubmenuItem(ToolsMenuName, _toolsMenu);

      _inspectorPlugin = new QuantumInspectorPlugin();
      AddInspectorPlugin(_inspectorPlugin);
      _createMenu = new QuantumAssetCreateMenu();
      AddContextMenuPlugin(EditorContextMenuPlugin.ContextMenuSlot.FilesystemCreate, _createMenu);
      _scriptMenu = new QuantumScriptCreateMenu();
      AddContextMenuPlugin(EditorContextMenuPlugin.ContextMenuSlot.FilesystemCreate, _scriptMenu);
      _sceneCreateMenu = new QuantumSceneCreateMenu();
      AddContextMenuPlugin(EditorContextMenuPlugin.ContextMenuSlot.FilesystemCreate, _sceneCreateMenu);
      _ragdollMenu = new QuantumRagdollMenu();
      AddContextMenuPlugin(EditorContextMenuPlugin.ContextMenuSlot.SceneTree, _ragdollMenu);
      _assetPanel = new QuantumAssetPanel();
      AddDock(_assetPanel);
      _statePanel = new QuantumStatePanel();
      AddDock(_statePanel);
      _frameDiffPanel = new QuantumFrameDiffPanel();
      AddDock(_frameDiffPanel);
      _stateDebugger = new QuantumStateDebugger(_statePanel, _frameDiffPanel);
      _statePanel.Attach(_stateDebugger);
      AddDebuggerPlugin(_stateDebugger);
      _exportPlugin = new QuantumExportPlugin();
      AddExportPlugin(_exportPlugin);
      _gizmoPlugin = new EntityPrototypeGizmoPlugin();
      AddNode3DGizmoPlugin(_gizmoPlugin);
      _gizmoPlugin.Attach(GetTree());
      _canvasEditor = new EntityPrototypeCanvasEditor();
      _canvasEditor.Attach(this);
      if (!_forceDrawOverForwarding) {
        SetForceDrawOverForwardingEnabled();
        _forceDrawOverForwarding = true;
      }
      s_plugin = this;

      // Connected by method name, not through a C# event: such a connection is resolved by name, so it stays equal across
      // an editor assembly reload and _ExitTree can disconnect it; a delegate connection restored by the reload is still
      // delivered but no longer equals a new delegate, so "-=" cannot remove it from the editor's file system.
      _assetIndexTimer = new Timer { OneShot = true, WaitTime = AssetIndexDebounceSeconds };
      _assetIndexTimer.Connect(Timer.SignalName.Timeout, new Callable(this, MethodName.OnAssetIndexTimeout));
      AddChild(_assetIndexTimer);
      _gameplayRebakeTimer = new Timer { OneShot = true, WaitTime = GameplayRebakeDelaySeconds };
      _gameplayRebakeTimer.Connect(Timer.SignalName.Timeout, new Callable(this, MethodName.OnGameplayRebakeTimeout));
      AddChild(_gameplayRebakeTimer);
      var fileSystem = EditorInterface.Singleton.GetResourceFilesystem();
      fileSystem.Connect(EditorFileSystem.SignalName.FilesystemChanged, new Callable(this, MethodName.OnFilesystemChanged));
      fileSystem.Connect(EditorFileSystem.SignalName.SourcesChanged, new Callable(this, MethodName.OnScanEnded));
      Connect(SignalName.SceneSaved, new Callable(this, MethodName.OnSceneSaved));
      EditorInterface.Singleton.GetFileSystemDock().Connect(FileSystemDock.SignalName.FilesMoved, new Callable(this, MethodName.OnFilesMoved));
      // While the editor starts, its first scan is still running and the tree is empty; its end signals a change.
      if (!fileSystem.IsScanning()) {
        _assetIndexTimer.Start();
      }

      // Its first run regenerates what changed while the editor was closed, before anything is built.
      _qtnWatcher = new QtnFileWatcher { Name = nameof(QtnFileWatcher) };
      AddChild(_qtnWatcher);
      _qtnWatcher.Start(ProjectSettings.GlobalizePath(ProjectRoot));

      // Only with a --quantum- argument (CI): it reports the run above instead of running the codegen again.
      _commandLine = QuantumEditorCommandLine.Create(OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs()), _qtnWatcher.StartResult);
      if (_commandLine != null) {
        AddChild(_commandLine);
      }
    }

    public override void _ExitTree() {
      _commandLine?.QueueFree();
      _commandLine = null;
      _qtnWatcher.Stop();
      _qtnWatcher.QueueFree();
      _qtnWatcher = null;
      EditorInterface.Singleton.GetFileSystemDock().Disconnect(FileSystemDock.SignalName.FilesMoved, new Callable(this, MethodName.OnFilesMoved));
      Disconnect(SignalName.SceneSaved, new Callable(this, MethodName.OnSceneSaved));
      var fileSystem = EditorInterface.Singleton.GetResourceFilesystem();
      fileSystem.Disconnect(EditorFileSystem.SignalName.SourcesChanged, new Callable(this, MethodName.OnScanEnded));
      fileSystem.Disconnect(EditorFileSystem.SignalName.FilesystemChanged, new Callable(this, MethodName.OnFilesystemChanged));
      _assetIndexTimer.QueueFree();
      _assetIndexTimer = null;
      _gameplayRebakeTimer.QueueFree();
      _gameplayRebakeTimer = null;
      s_plugin = null;
      _canvasEditor.Detach();
      _canvasEditor.Dispose(); // ours alone (DEC-129)
      _canvasEditor = null;
      _gizmoPlugin.Detach(GetTree());
      RemoveNode3DGizmoPlugin(_gizmoPlugin);
      // The editor's list dropped it; released here, on the main thread, as its destructor redraws the editor's gizmos.
      _gizmoPlugin.Dispose();
      _gizmoPlugin = null;
      RemoveExportPlugin(_exportPlugin);
      _exportPlugin.Dispose(); // the editor's export list dropped it; the wrapper is its last owner (DEC-129)
      _exportPlugin = null;
      RemoveDebuggerPlugin(_stateDebugger);
      _statePanel.Attach(null);
      _stateDebugger.Dispose(); // the editor's debugger list dropped it; the wrapper is its last owner (DEC-129)
      _stateDebugger = null;
      RemoveDock(_frameDiffPanel);
      _frameDiffPanel.QueueFree();
      _frameDiffPanel = null;
      RemoveDock(_statePanel);
      _statePanel.QueueFree();
      _statePanel = null;
      RemoveDock(_assetPanel);
      _assetPanel.QueueFree();
      _assetPanel = null;
      RemoveContextMenuPlugin(_ragdollMenu);
      _ragdollMenu = null;
      RemoveContextMenuPlugin(_sceneCreateMenu);
      _sceneCreateMenu = null;
      RemoveContextMenuPlugin(_scriptMenu);
      _scriptMenu = null;
      RemoveContextMenuPlugin(_createMenu);
      _createMenu = null;
      RemoveInspectorPlugin(_inspectorPlugin);
      _inspectorPlugin = null;
      RemoveToolMenuItem(ToolsMenuName); // frees the submenu
      _toolsMenu = null;
      _addonUpgradeDialog.QueueFree();
      _addonUpgradeDialog = null;
    }

    void ISerializationListener.OnBeforeSerialize() {
    }

    /// <summary>
    /// Godot calls it after it loaded a new game assembly into the editor, with the gameplay assembly
    /// (<c>Quantum.Simulation</c>) it references; the plugin then bakes the levels and entity prototype scenes whose outputs other
    /// gameplay types made (<see cref="ScheduleGameplayRebake"/>).
    /// </summary>
    void ISerializationListener.OnAfterDeserialize() {
      s_plugin = this;
      ScheduleGameplayRebake();
    }

    /// <summary>
    /// Registers the addon's project settings with their defaults and editor hints, on every load: Godot keeps the
    /// property info only while the editor runs, and saves a setting to <c>project.godot</c> only when it differs from its
    /// initial value.
    /// </summary>
    internal static void RegisterProjectSettings() {
      const string name = GodotSpace.PixelsPerUnitSetting;
      if (!ProjectSettings.HasSetting(name)) {
        ProjectSettings.SetSetting(name, GodotSpace.DefaultPixelsPerUnit);
      }
      ProjectSettings.SetInitialValue(name, GodotSpace.DefaultPixelsPerUnit);
      // Disposed here, not left to the finalizer thread (DEC-078).
      using var info = new Godot.Collections.Dictionary {
        { "name", name },
        { "type", (int)Variant.Type.Float },
        { "hint", (int)PropertyHint.Range },
        { "hint_string", $"{GodotSpace.MinPixelsPerUnit.ToString(CultureInfo.InvariantCulture)},{GodotSpace.MaxPixelsPerUnit.ToString(CultureInfo.InvariantCulture)},0.01" },
      };
      ProjectSettings.AddPropertyInfo(info);
      ProjectSettings.SetAsBasic(name, true);
    }

    public override bool _Handles(GodotObject @object) => _canvasEditor?.Handles(@object) == true;

    public override void _Edit(GodotObject @object) => _canvasEditor?.Edit(@object);

    public override bool _ForwardCanvasGuiInput(InputEvent @event) => _canvasEditor?.Input(@event) == true;

    public override void _ForwardCanvasDrawOverViewport(Control viewportControl) => _canvasEditor?.DrawHandles(viewportControl);

    public override void _ForwardCanvasForceDrawOverViewport(Control viewportControl) => _canvasEditor?.Draw(viewportControl);

    /// <summary>
    /// Before play: generates the simulation code (<see cref="RunQtnCodeGenBeforePlay"/>), then bakes the stale scenes
    /// (<see cref="QuantumSceneBaker.StaleScenes"/>) and the moved ones whose bake has not run yet, and rebuilds the
    /// asset index; an error in any step, or generated code that changed, cancels play. Godot calls it after its C#
    /// build, and only when that succeeded; the bake uses the types the editor loaded before that build.
    /// </summary>
    public override bool _Build() {
      return RunQtnCodeGenBeforePlay(ProjectSettings.GlobalizePath(ProjectRoot)) && BakeProjectScenes(TakeScenesToBake(), all: false, reportSummary: false);
    }

    /// <summary>
    /// Before export (<see cref="QuantumExportPlugin"/>): bakes the stale scenes and the pending moved scenes and rebuilds
    /// the asset index, as <see cref="_Build"/> does, and returns whether that succeeded. The export plugin is in the
    /// editor's export list only while this plugin is in the tree, so it hands over this plugin's pending moves.
    /// </summary>
    internal static bool BakeBeforeExport() {
      var scenes = s_plugin != null ? s_plugin.TakeScenesToBake() : QuantumSceneBaker.StaleScenes(ProjectRoot);
      return BakeProjectScenes(scenes, all: false, reportSummary: false);
    }

    /// <summary>
    /// After the editor loaded a new game assembly: bakes the stale scenes a second later, debounced
    /// (<see cref="RebakeStaleScenes"/>). Levels and entity prototype scenes baked with another gameplay assembly are stale
    /// (<see cref="QuantumSceneBaker.StaleScenes"/>); the bake in <see cref="_Build"/> cannot catch them before play,
    /// since Godot loads the assembly it built only after play has started. Until this bake runs, play uses the previous
    /// outputs, and the next <see cref="_Build"/> bakes what it did not reach.
    /// </summary>
    internal void ScheduleGameplayRebake() {
      _gameplayRebakeTimer?.Start();
    }

    void OnGameplayRebakeTimeout() {
      RebakeStaleScenes(EditorInterface.Singleton.IsPlayingScene());
    }

    /// <summary>
    /// The bake of <see cref="ScheduleGameplayRebake"/>: the stale and the moved scenes, as <see cref="_Build"/> bakes
    /// them, when there are any. It waits, checking every second, while a scene plays (<paramref name="playing"/>: the
    /// game process loads outputs on demand), while the editor scans or a rescan is pending (the bake lists the
    /// <c>.tres</c> files from the editor's file system).
    /// </summary>
    internal void RebakeStaleScenes(bool playing) {
      if (playing || _rescanPending || EditorInterface.Singleton.GetResourceFilesystem().IsScanning()) {
        _gameplayRebakeTimer.Start();
        return;
      }
      var scenes = TakeScenesToBake();
      if (scenes.Count > 0) {
        BakeProjectScenes(scenes, all: false, reportSummary: false);
      }
    }

    /// <summary>
    /// The stale scenes (<see cref="QuantumSceneBaker.StaleScenes"/>) and the recorded scenes among the pending moves
    /// (<see cref="TakeMovedScenes"/>), which it forgets: a moved scene's old path is stale, and baking it without its
    /// new path would drop its record.
    /// </summary>
    List<string> TakeScenesToBake() {
      return QuantumSceneBaker.StaleScenes(ProjectRoot).Union(TakeMovedScenes(), StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The codegen step of <see cref="_Build"/>. Godot runs the plugins' <c>_Build()</c> in the order they were added,
    /// its own C# plugin, which builds the game, first. Generated files this run writes or deletes were therefore not in
    /// that build: it returns <see langword="false"/> with an error, so play is cancelled and the next play builds them.
    /// <see cref="QtnFileWatcher"/> keeps <c>Generated/</c> current, so this happens only after a change it could not
    /// see. Returns <see langword="false"/> on a codegen error too.
    /// </summary>
    internal static bool RunQtnCodeGenBeforePlay(string projectDir) {
      var result = RunQtnCodeGen(projectDir, reportSummary: false);
      var changed = result.WrittenFiles.Count + result.DeletedFiles.Count;
      if (result.Success && changed > 0) {
        GD.PushError($"Quantum: Qtn CodeGen changed {changed} generated files after Godot's C# build; play again to build them.");
        return false;
      }
      return result.Success;
    }

    /// <summary>
    /// Right before the editor saves a scene (and on other occasions, such as before play), gives the views and the
    /// <see cref="QuantumMap"/> nodes of every open scene that have no valid GUID a new one
    /// (<see cref="QuantumSceneBaker.AssignViewGuids"/>, <see cref="QuantumSceneBaker.AssignMapGuids"/>), so it is saved
    /// with the scene. A game's view script is not a tool script, so the view node cannot do it in the editor itself;
    /// map nodes get theirs at the same moment, so a GUID is never assigned to a scene that is not saved.
    /// </summary>
    public override void _ApplyChanges() {
      foreach (var root in EditorInterface.Singleton.GetOpenSceneRoots()) {
        QuantumSceneBaker.AssignViewGuids(root);
        QuantumSceneBaker.AssignMapGuids(root);
        QuantumSceneBaker.AssignPrototypeGuids(root);
      }
    }

    /// <summary>
    /// Bakes <paramref name="scenes"/> of the game, or every scene when <paramref name="all"/> is set
    /// (<see cref="QuantumSceneBaker.BakeAll"/>); the index is rebuilt in both cases. Reports it in the editor's output:
    /// each error and warning, then a summary line when <paramref name="reportSummary"/> is set or the bake wrote or
    /// deleted a file or failed. Lists the errors in the asset panel. Tells the editor's file system about the files it changed
    /// (<see cref="RequestRescan"/>). Returns <see cref="QuantumBakeResult.Success"/>.
    /// </summary>
    internal static bool BakeProjectScenes(IReadOnlyList<string> scenes, bool all, bool reportSummary) {
      var fileSystem = EditorInterface.Singleton.GetResourceFilesystem();
      var files = QuantumAssetIndexBuilder.ListTresFiles(fileSystem.GetFilesystem());
      var result = all
        ? QuantumSceneBaker.BakeAll(ProjectRoot, QuantumSceneBaker.ListSceneFiles(fileSystem.GetFilesystem()), files)
        : QuantumSceneBaker.Bake(ProjectRoot, scenes, files);
      foreach (var error in result.Errors) {
        GD.PushError(error);
      }
      foreach (var warning in result.Warnings) {
        GD.PushWarning(warning);
      }
      var outputsChanged = result.WrittenFiles.Count + result.DeletedFiles.Count > 0;
      if (reportSummary || outputsChanged || result.IndexWritten || !result.Success) {
        GD.Print($"Quantum: baked {result.BakedScenes.Count} scenes in {result.Elapsed.TotalMilliseconds:0} ms: {result.RemovedScenes.Count} records removed, " +
          $"{result.WrittenFiles.Count} outputs written, {result.DeletedFiles.Count} deleted, index {(result.IndexWritten ? "written" : "unchanged")}, " +
          $"{result.Errors.Count} errors.");
      }
      if (outputsChanged) {
        s_plugin?.RequestRescan(); // a new Baked/ folder is unknown to UpdateFile
      } else if (result.IndexWritten) {
        fileSystem.UpdateFile(ProjectRoot + QuantumAssetIndexBuilder.IndexFile);
      }
      s_plugin?._assetPanel.Refresh(result.Errors);
      return result.Success;
    }

    /// <summary>
    /// Rescans the editor's file system for the files a bake or the codegen wrote or deleted: now, or once the running scan
    /// has ended. Godot ignores <c>scan()</c> while a scan runs, and also after its thread has ended but before the main
    /// thread has joined it, although <c>IsScanning()</c> is already false then
    /// (<c>docs/known-godot-issues/godot-editor-scan-ignored-while-scanning.md</c>). The request therefore stays pending
    /// until a <c>Scan()</c> call starts a scan, and every scan's end tries it again (<see cref="OnScanEnded"/>). It never
    /// calls <c>Scan()</c> while <c>IsScanning()</c> is true, which it is during the editor's first scan, so a request
    /// from the plugin's load runs at that scan's end and does not run it again
    /// (<c>docs/known-godot-issues/godot-editor-scan-during-first-scan.md</c>).
    /// </summary>
    void RequestRescan() {
      _rescanPending = true;
      RunPendingRescan();
    }

    void RunPendingRescan() {
      var fileSystem = EditorInterface.Singleton.GetResourceFilesystem();
      if (!_rescanPending || fileSystem.IsScanning()) {
        return;
      }
      fileSystem.Scan();
      // The editor scans on a thread, so a scan that started is still running here; an ignored call leaves none.
      _rescanPending = !fileSystem.IsScanning();
    }

    /// <summary>
    /// Godot emits <c>sources_changed</c> at the end of every scan, a full one or a check for changes, after the main
    /// thread has joined the scan's thread (<c>filesystem_changed</c> follows only a full scan or a change found), so a
    /// <c>Scan()</c> here starts a scan.
    /// </summary>
    void OnScanEnded(bool exist) {
      RunPendingRescan();
    }

    /// <summary>Rebuilds the game's asset index from the <c>.tres</c> files the editor's file system lists.</summary>
    internal static bool RebuildProjectAssetIndex(bool reportSummary) {
      var files = QuantumAssetIndexBuilder.ListTresFiles(EditorInterface.Singleton.GetResourceFilesystem().GetFilesystem());
      return RebuildAssetIndex(ProjectRoot, files, reportSummary);
    }

    /// <summary>
    /// Runs <see cref="QuantumAssetIndexBuilder.Rebuild"/> on <paramref name="root"/> and reports it in the editor's
    /// output: each error, then a summary line when <paramref name="reportSummary"/> is set or the index was written or
    /// has errors. For the game's index (<paramref name="root"/> <c>res://</c>) it also lists the errors in the asset
    /// panel. Returns <see cref="QuantumAssetIndexBuildResult.Success"/>.
    /// </summary>
    internal static bool RebuildAssetIndex(string root, IReadOnlyList<string> files, bool reportSummary) {
      var result = QuantumAssetIndexBuilder.Rebuild(root, files);
      foreach (var error in result.Errors) {
        GD.PushError(error);
      }
      if (reportSummary || result.Written || !result.Success) {
        GD.Print($"Quantum: asset index rebuilt in {result.Elapsed.TotalMilliseconds:0} ms: {result.AssetCount} assets, " +
          $"{(result.Written ? "written" : "unchanged")}, {result.Errors.Count} errors.");
      }
      if (root == ProjectRoot) {
        if (result.Written) {
          EditorInterface.Singleton.GetResourceFilesystem().UpdateFile(root + QuantumAssetIndexBuilder.IndexFile);
        }
        s_plugin?._assetPanel.Refresh(result.Errors);
      }
      return result.Success;
    }

    /// <summary>
    /// Runs <see cref="QtnCodeGen"/> on <paramref name="projectDir"/> and reports it in the editor's output: errors and
    /// warnings, then a summary line when <paramref name="reportSummary"/> is set or the run changed or failed. Rescans
    /// the editor's file system when files changed (<see cref="RequestRescan"/>), once the running scan has ended when
    /// one runs. At the editor's start the plugin loads inside the first scan, which has listed the folders before and
    /// would run again from inside itself on a <c>Scan()</c>
    /// (<c>docs/known-godot-issues/godot-editor-scan-during-first-scan.md</c>): the rescan runs at its end. Returns the
    /// result.
    /// </summary>
    internal static QtnCodeGenResult RunQtnCodeGen(string projectDir, bool reportSummary) {
      var result = QtnCodeGen.Run(projectDir);
      foreach (var diagnostic in result.Diagnostics) {
        if (diagnostic.IsError) {
          GD.PushError(diagnostic.ToString());
        } else {
          GD.PushWarning(diagnostic.ToString());
        }
      }

      var changed = result.WrittenFiles.Count + result.DeletedFiles.Count > 0;
      if (!result.Success) {
        GD.Print($"Quantum: Qtn CodeGen failed, {QtnCodeGen.OutputFolder}/ left unchanged.");
      } else if (reportSummary || changed) {
        GD.Print($"Quantum: Qtn CodeGen finished in {result.Elapsed.TotalMilliseconds:0} ms: {result.QtnFiles.Count} .qtn files, " +
          $"{result.WrittenFiles.Count} files written, {result.DeletedFiles.Count} deleted.");
      }
      if (changed) {
        s_plugin?.RequestRescan();
      }
      return result;
    }

    void OnToolsMenuIdPressed(long id) {
      switch (id) {
        case UpgradeAddonMenuId:
          _addonUpgradeDialog.PopupFileDialog();
          break;
        case RunQtnCodeGenId:
          RunQtnCodeGen(ProjectSettings.GlobalizePath(ProjectRoot), reportSummary: true);
          break;
        case RebuildAssetIndexId:
          RebuildProjectAssetIndex(reportSummary: true);
          break;
        case BakeCurrentSceneId:
          BakeCurrentScene();
          break;
        case BakeAllScenesId:
          BakeProjectScenes(Array.Empty<string>(), all: true, reportSummary: true);
          break;
      }
    }

    /// <summary>Bakes the file of the scene open in the editor; unsaved changes are not in it.</summary>
    static void BakeCurrentScene() {
      var path = EditorInterface.Singleton.GetEditedSceneRoot()?.SceneFilePath;
      if (string.IsNullOrEmpty(path)) {
        GD.PushError("Quantum: the current scene has no file yet; save it, which also bakes it.");
        return;
      }
      BakeProjectScenes(new[] { path }, all: false, reportSummary: true);
    }

    void OnSceneSaved(string path) {
      if (path.StartsWith(ProjectRoot, StringComparison.Ordinal)) {
        BakeProjectScenes(new[] { path }, all: false, reportSummary: false);
      }
    }

    /// <summary>
    /// The FileSystem dock moved or renamed a file (also each file of a moved folder); it is on disk at its new path. A
    /// moved file keeps its modification time, so nothing else makes its new path stale: the move is kept for the next
    /// bake of moved scenes, which waits for the dock to finish (its dependency updates and rescan).
    /// </summary>
    void OnFilesMoved(string oldFile, string newFile) {
      // A file moved again before that bake keeps the path it had before its first move.
      _movedFiles[newFile] = _movedFiles.Remove(oldFile, out var original) ? original : oldFile;
      _assetIndexTimer.Start();
    }

    /// <summary>The recorded scenes among the moved files, old and new paths (<see cref="QuantumSceneBaker.MovedScenes"/>); forgets the moves.</summary>
    List<string> TakeMovedScenes() {
      if (_movedFiles.Count == 0) {
        return new List<string>();
      }
      var scenes = QuantumSceneBaker.MovedScenes(ProjectRoot, _movedFiles);
      _movedFiles.Clear();
      return scenes;
    }

    void OnFilesystemChanged() {
      _assetPanel.RefreshIfIndexChanged(); // an index changed outside the editor (a checkout) needs no rebuild to show
      // A game without an index gets it at once, not after the debounce: an import-only run (--import) quits right after
      // the first scan's change signal.
      if (!FileAccess.FileExists(ProjectRoot + QuantumAssetIndexBuilder.IndexFile) && !EditorInterface.Singleton.GetResourceFilesystem().IsScanning()) {
        _assetIndexTimer.Stop();
        RebuildProjectAssetIndex(reportSummary: false);
        return;
      }
      _assetIndexTimer.Start(); // restarts a running timer: one rebuild per burst of changes
    }

    void OnAssetIndexTimeout() {
      // A scan in progress, or the pending rescan, signals a change when it ends, which starts the timer again; until
      // then the editor's file list misses what a bake or the codegen changed.
      if (_rescanPending || EditorInterface.Singleton.GetResourceFilesystem().IsScanning()) {
        return;
      }
      // A bake rebuilds the index too.
      var moved = TakeMovedScenes();
      if (moved.Count > 0) {
        BakeProjectScenes(moved, all: false, reportSummary: false);
      } else {
        RebuildProjectAssetIndex(reportSummary: false);
      }
    }
  }
}
#endif
