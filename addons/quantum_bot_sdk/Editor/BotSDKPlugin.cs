#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System.Collections.Generic;
  using System.Linq;
  using Godot;

  /// <summary>
  /// The editor plugin of the Bot SDK. <c>Project &gt; Tools</c> imports documents of the Unity Bot SDK and compiles
  /// documents. For scripts and CI, a headless editor does the same and quits, with exit code 1 after an error:
  /// <c>godot --headless --editor --path &lt;game&gt; -- [--bot-import=&lt;file.xml&gt; ...] [--bot-folder=res://...]
  /// [--bot-compile]</c>.
  /// </summary>
  [Tool]
  public partial class BotSDKPlugin : EditorPlugin, ISerializationListener {
    const string ImportItem = "Bot SDK: Import Unity Document...";
    const string CompileItem = "Bot SDK: Compile All Documents";
    const string ImportArgument = "--bot-import=";
    const string FolderArgument = "--bot-folder=";
    const string CompileArgument = "--bot-compile";
    const string DefaultFolder = "res://QuantumUser/BotDocuments";

    const string RuntimeAutoload = "BotSDKRuntime";
    const string RuntimeAutoloadPath = "res://addons/quantum_bot_sdk/Runtime/Debugger/BotSDKRuntime.cs";

    /// <summary>Frames in a row without a scan before the command line runs or quits.</summary>
    const int IdleFrames = 10;

    EditorFileDialog _files;
    BotEditor _editor;

    /// <summary>Holds <see cref="_editor"/> as a tab beside 2D, 3D and Script, or in a window of its own.</summary>
    EditorDock _dock;

    /// <summary>Stays across an assembly reload, with what it knows of the running games.</summary>
    BotDebugger _debugger;
    BotInspectorPlugin _inspectors;

    /// <summary>What the graph editor showed, across an assembly reload. Godot keeps the documents themselves.</summary>
    BotDocumentAsset _reloadDocument;
    Godot.Collections.Array<BotDocumentAsset> _reloadChanged = new();
    string _reloadGraph = "";
    List<string> _arguments;
    int _idleFrames;
    int _exitCode = -1;

    public override void _EnterTree() {
      if (!ProjectSettings.HasSetting(BotDocumentFiles.OutputFolderSetting)) {
        ProjectSettings.SetSetting(BotDocumentFiles.OutputFolderSetting, BotDocumentFiles.DefaultOutputFolder);
      }
      ProjectSettings.SetInitialValue(BotDocumentFiles.OutputFolderSetting, BotDocumentFiles.DefaultOutputFolder);
      ProjectSettings.AddPropertyInfo(new Godot.Collections.Dictionary {
        { "name", BotDocumentFiles.OutputFolderSetting },
        { "type", (int)Variant.Type.String },
        { "hint", (int)PropertyHint.Dir },
      });
      ProjectSettings.SetAsBasic(BotDocumentFiles.OutputFolderSetting, true);

      _debugger = new BotDebugger();
      AddDebuggerPlugin(_debugger);
      // Not in _EnablePlugin: projects that had the plugin before it had an autoload need it too.
      if (!ProjectSettings.HasSetting($"autoload/{RuntimeAutoload}")) {
        AddAutoloadSingleton(RuntimeAutoload, RuntimeAutoloadPath);
      }
      _inspectors = new BotInspectorPlugin();
      AddInspectorPlugin(_inspectors);
      CreateEditor();
      AddToolMenuItem(ImportItem, Callable.From(PickDocuments));
      AddToolMenuItem(CompileItem, Callable.From(CompileAll));

      _arguments = OS.GetCmdlineUserArgs().Where(a => a.StartsWith("--bot-", System.StringComparison.Ordinal)).ToList();
    }

    public override void _DisablePlugin() => RemoveAutoloadSingleton(RuntimeAutoload);

    public override void _ExitTree() {
      RemoveEditor();
      RemoveDebuggerPlugin(_debugger);
      _debugger = null;
      RemoveInspectorPlugin(_inspectors);
      _inspectors = null;
      RemoveToolMenuItem(ImportItem);
      RemoveToolMenuItem(CompileItem);
      _files?.QueueFree();
      _files = null;
    }

    // ---- graph editor ----

    void CreateEditor() {
      _editor = new BotEditor();
      _dock = new EditorDock {
        Title = "Bot SDK",
        LayoutKey = "quantum_bot_sdk",
        IconName = "GraphEdit",
        DefaultSlot = EditorDock.DockSlot.MainScreen,
        AvailableLayouts = EditorDock.DockLayout.MainScreen | EditorDock.DockLayout.Floating,
        AllowSwitchScreen = true,
      };
      _dock.AddChild(_editor);
      _editor.Agents.Connect(_debugger);
      _debugger.Connect(_editor.Agents);
      AddDock(_dock);
    }

    void RemoveEditor() {
      if (_dock != null) {
        RemoveDock(_dock);
        _dock.QueueFree();
      }
      (_dock, _editor) = (null, null);
    }

    public override bool _Handles(GodotObject @object) => @object is BotDocumentAsset;

    public override void _Edit(GodotObject @object) {
      // Null comes when something else is edited. The document stays open.
      if (@object is BotDocumentAsset asset && _editor != null) {
        _editor.SetDocument(asset);
        _dock.MakeVisible();
      }
    }

    public override void _SaveExternalData() => _editor?.SaveAll();

    public override string _GetUnsavedStatus(string forScene) {
      return forScene.Length == 0 && _editor?.UnsavedFiles is { Length: > 0 } files ? $"Save changes in these AI documents?\n{string.Join("\n", files)}" : "";
    }

    void ISerializationListener.OnBeforeSerialize() {
      _reloadDocument = _editor?.Asset;
      _reloadGraph = _editor?.Graph ?? "";
      _reloadChanged = new Godot.Collections.Array<BotDocumentAsset>(_editor?.Changed ?? new List<BotDocumentAsset>());
    }

    /// <summary>The controls lose their C# state in an assembly reload, so the graph editor is made again.</summary>
    void ISerializationListener.OnAfterDeserialize() => CallDeferred(MethodName.RecreateEditor);

    void RecreateEditor() {
      var wasVisible = _dock?.IsVisibleInTree() ?? false;
      RemoveEditor();
      CreateEditor();
      _editor.SetChanged(_reloadChanged);
      _editor.SetDocument(_reloadDocument, _reloadGraph);
      if (wasVisible) {
        _dock.MakeVisible();
      }
    }

    public override void _Process(double delta) {
      if (_arguments == null || _arguments.Count == 0) {
        // Godot starts this method by itself. It must never quit an editor that somebody uses.
        SetProcess(false);
        return;
      }
      _idleFrames = EditorInterface.Singleton.GetResourceFilesystem().IsScanning() ? 0 : _idleFrames + 1;
      if (_idleFrames < IdleFrames) {
        return;
      }
      _idleFrames = 0;
      if (_exitCode < 0) {
        _exitCode = RunCommandLine() ? 0 : 1;
      } else {
        SetProcess(false);
        GD.Print($"Bot SDK: command line {(_exitCode == 0 ? "passed" : "failed")}; exit code {_exitCode}.");
        GetTree().Quit(_exitCode);
      }
    }

    bool RunCommandLine() {
      var passed = true;
      foreach (var unknown in _arguments.Where(a => a != CompileArgument && !a.StartsWith(ImportArgument) && !a.StartsWith(FolderArgument))) {
        GD.PushError($"Bot SDK: unknown argument '{unknown}'.");
        passed = false;
      }
      var folder = _arguments.LastOrDefault(a => a.StartsWith(FolderArgument))?[FolderArgument.Length..] ?? DefaultFolder;
      foreach (var file in _arguments.Where(a => a.StartsWith(ImportArgument))) {
        passed &= BotDocumentFiles.Import(file[ImportArgument.Length..], folder) != null;
      }
      if (_arguments.Contains(CompileArgument)) {
        passed &= Compile(BotDocumentFiles.List());
      }
      return passed & BotDocumentFiles.Refresh();
    }

    void PickDocuments() {
      if (_files == null) {
        _files = new EditorFileDialog {
          Access = FileDialog.AccessEnum.Filesystem,
          FileMode = FileDialog.FileModeEnum.OpenFiles,
          Title = "Import Bot SDK documents of a Unity project",
        };
        _files.AddFilter("*.xml", "Bot SDK documents");
        _files.FilesSelected += ImportFiles;
        EditorInterface.Singleton.GetBaseControl().AddChild(_files);
      }
      _files.PopupFileDialog();
    }

    /// <summary>Imports the files into the folder that is open in the FileSystem dock.</summary>
    void ImportFiles(string[] files) {
      var folder = EditorInterface.Singleton.GetCurrentDirectory();
      var imported = files.Select(f => BotDocumentFiles.Import(f, folder)).Where(f => f != null).ToList();
      Compile(imported);
      BotDocumentFiles.Refresh();
    }

    void CompileAll() {
      Compile(BotDocumentFiles.List());
      BotDocumentFiles.Refresh();
    }

    bool Compile(List<string> documents) {
      _editor?.SaveAll();
      var failed = documents.Count(d => !BotDocumentFiles.Compile(d));
      GD.Print($"Bot SDK: {documents.Count} documents compiled, {failed} with errors.");
      return failed == 0;
    }
  }
}
#endif
