#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using Godot;

  /// <summary>
  /// The "Quantum Assets" bottom panel (AB "Editor tools for assets", R005 F6): the game's asset index as a table with
  /// the columns GUID (Quantum's text form, the column as wide as its widest GUID), type (short name, full name as
  /// tooltip), Quantum path and file. It lists the errors of the last index rebuild or bake the plugin ran, each in one
  /// cell across the row in the editor's error colour, then the Assets section (authored assets and bake outputs), then
  /// the Views section (type <see cref="EntityView"/>, no Quantum path, the scene as file). A search box filters the rows
  /// by a case-insensitive substring of the GUID text, the type's full name, the Quantum path and the file (an error's
  /// text). A click selects the row's file in the FileSystem dock; an asset row also opens the file in the inspector,
  /// which loads it; a view or error row only selects its file. "Copy GUID" and "Copy Path" copy the selected row's GUID
  /// text and Quantum path; "Rebuild Index" runs the menu's "Rebuild Asset Index". Only the index file is read to fill
  /// and filter (<see cref="QuantumAssetIndexReader"/>, DEC-095), never an asset or scene file. Added and removed by
  /// <see cref="QuantumEditorPlugin"/>, which calls <see cref="Refresh"/> after every rebuild and bake it runs and
  /// <see cref="RefreshIfIndexChanged"/> after the editor's file system changed; the panel does the latter itself when
  /// it is shown. Editor main thread.
  /// </summary>
  [Tool]
  public partial class QuantumAssetPanel : EditorDock, ISerializationListener {
    /// <summary>The title of the panel's tab.</summary>
    internal const string PanelTitle = "Quantum Assets";

    internal const int GuidColumn = 0;
    internal const int TypeColumn = 1;
    internal const int PathColumn = 2;
    internal const int FileColumn = 3;

    /// <summary>Row kinds, stored as the metadata of a row's GUID column.</summary>
    internal const int AssetRow = 0;
    internal const int ViewRow = 1;
    internal const int ErrorRow = 2;

    /// <summary>Separates an error's file from its message: every index builder and baker error starts with its path.</summary>
    const string ErrorFileSeparator = ": ";

    // Saved and restored by Godot across an assembly reload, as every field of a Variant type is; the controls are
    // children, which the reload keeps. The constructor runs again on a reload, so it creates no children.
    string _indexPath = QuantumAssetIndexReader.ProjectIndexPath;
    string[] _errors = Array.Empty<string>();
    int _refreshCount;
    LineEdit _search;
    Button _copyGuid;
    Button _copyPath;
    Label _summary;
    Tree _tree;

    /// <summary>
    /// Not a Variant type: disposed before an assembly reload (<see cref="ISerializationListener.OnBeforeSerialize"/>), so no index is left to
    /// the finalizer; the next fill creates a new one, which reads the file.
    /// </summary>
    QuantumAssetIndexReader _reader;

    /// <summary>Godot creates editor scripts through this constructor, also after an assembly reload.</summary>
    public QuantumAssetPanel() {
      Title = PanelTitle;
      DefaultSlot = DockSlot.Bottom;
      AvailableLayouts = DockLayout.Horizontal | DockLayout.Floating;
    }

    /// <param name="indexPath">The index file the panel shows, for the tests; the plugin's panel shows the game's.</param>
    internal QuantumAssetPanel(string indexPath) : this() {
      _indexPath = indexPath;
    }

    /// <summary>The table, for the tests.</summary>
    internal Tree Tree => _tree;

    /// <summary>The search box, for the tests.</summary>
    internal LineEdit Search => _search;

    /// <summary>The line above the table: how many rows are shown of how many.</summary>
    internal Label Summary => _summary;

    /// <summary>How many times the panel was filled, for the tests.</summary>
    internal int RefreshCount => _refreshCount;

    /// <summary>The errors the panel lists, those of the last rebuild or bake.</summary>
    internal IReadOnlyList<string> Errors => _errors;

    public override void _Ready() {
      var content = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
      AddChild(content);
      var toolbar = new HBoxContainer();
      content.AddChild(toolbar);
      _search = new LineEdit {
        PlaceholderText = "Filter by GUID, type, Quantum path or file",
        ClearButtonEnabled = true,
        SizeFlagsHorizontal = SizeFlags.ExpandFill,
      };
      _copyGuid = new Button { Text = "Copy GUID", Disabled = true, TooltipText = "Copies the selected entry's GUID in Quantum's text form." };
      _copyPath = new Button { Text = "Copy Path", Disabled = true, TooltipText = "Copies the selected asset's Quantum path." };
      var rebuild = new Button { Text = "Rebuild Index", TooltipText = "Rebuilds the asset index (Project → Tools → Quantum → Rebuild Asset Index)." };
      _summary = new Label();
      toolbar.AddChild(_search);
      toolbar.AddChild(_copyGuid);
      toolbar.AddChild(_copyPath);
      toolbar.AddChild(rebuild);
      toolbar.AddChild(_summary);

      _tree = new Tree {
        Columns = 4,
        ColumnTitlesVisible = true,
        HideRoot = true,
        SelectMode = Tree.SelectModeEnum.Row,
        SizeFlagsVertical = SizeFlags.ExpandFill,
      };
      _tree.SetColumnTitle(GuidColumn, "GUID");
      _tree.SetColumnTitle(TypeColumn, "Type");
      _tree.SetColumnTitle(PathColumn, "Quantum Path");
      _tree.SetColumnTitle(FileColumn, "File");
      // The GUID column takes the width of its widest GUID, which its cells do not trim (AddRow): the tree measures them
      // with its theme's font and margins, which follow the editor scale. The other columns share the rest.
      _tree.SetColumnExpand(GuidColumn, false);
      _tree.SetColumnExpandRatio(TypeColumn, 1);
      _tree.SetColumnExpandRatio(PathColumn, 2);
      _tree.SetColumnExpandRatio(FileColumn, 2);
      for (var column = 0; column < _tree.Columns; ++column) {
        _tree.SetColumnClipContent(column, column != GuidColumn);
      }
      content.AddChild(_tree);

      // Signals of children, freed with them: C# events are fine here (DEC-082 is about connections we remove).
      _search.TextChanged += OnSearchChanged;
      _tree.ItemSelected += OnItemSelected;
      _copyGuid.Pressed += CopyGuid;
      _copyPath.Pressed += CopyPath;
      rebuild.Pressed += Rebuild;
      Fill();
    }

    public override void _Notification(int what) {
      if (what == NotificationVisibilityChanged && _tree != null && IsVisibleInTree()) {
        RefreshIfIndexChanged();
      } else if (what == NotificationPredelete) {
        DisposeReader();
      }
    }

    void ISerializationListener.OnBeforeSerialize() {
      DisposeReader();
    }

    void ISerializationListener.OnAfterDeserialize() {
    }

    /// <summary>
    /// After an index rebuild or a bake: lists <paramref name="errors"/>, the run's errors, reads the index file again
    /// if its bytes changed, and fills the table.
    /// </summary>
    internal void Refresh(IReadOnlyList<string> errors) {
      _errors = errors.ToArray();
      Reader.Refresh();
      Fill();
    }

    /// <summary>Fills the table again when the index file's bytes changed since it was read; does nothing otherwise.</summary>
    internal void RefreshIfIndexChanged() {
      if (Reader.Refresh()) {
        Fill();
      }
    }

    /// <summary>
    /// The file a click on <paramref name="item"/> selects in the FileSystem dock, and whether it also opens it in the
    /// inspector: only an asset row does; a view row selects its scene and an error row the file its error starts with
    /// (<see cref="SplitError"/>). Null for a row without a file.
    /// </summary>
    internal static (string File, bool Open) ClickTarget(TreeItem item) {
      var kind = Kind(item);
      var file = kind == ErrorRow ? SplitError(item.GetText(GuidColumn)).File : item.GetText(FileColumn);
      return (string.IsNullOrEmpty(file) ? null : file, kind == AssetRow && !string.IsNullOrEmpty(file));
    }

    /// <summary>What "Copy GUID" copies for <paramref name="item"/>: the GUID in Quantum's text form; null for an error row.</summary>
    internal static string GuidText(TreeItem item) {
      return item == null || Kind(item) == ErrorRow ? null : item.GetText(GuidColumn);
    }

    /// <summary>What "Copy Path" copies for <paramref name="item"/>: an asset's Quantum path; null for a view or an error row.</summary>
    internal static string PathText(TreeItem item) {
      return item == null || Kind(item) != AssetRow ? null : item.GetText(PathColumn);
    }

    /// <summary>
    /// The file an index builder or baker error is about: the text before the first <c>": "</c>, with which every such
    /// error starts (the editor allows no <c>:</c> in a file name, and <c>res://</c> has none followed by a space); empty
    /// when there is none. A file created outside the editor with <c>": "</c> in its name is split at that point; the
    /// row then names a file the editor's file system does not list, which a click does not select.
    /// </summary>
    internal static (string File, string Message) SplitError(string error) {
      var separator = error.IndexOf(ErrorFileSeparator, StringComparison.Ordinal);
      return separator > 0 ? (error.Substring(0, separator), error.Substring(separator + ErrorFileSeparator.Length)) : ("", error);
    }

    /// <summary>The type name without its namespace: <c>Quantum.PhysicsMaterial</c> is <c>PhysicsMaterial</c>.</summary>
    internal static string ShortTypeName(string fullName) {
      return fullName.Substring(fullName.LastIndexOf('.') + 1);
    }

    QuantumAssetIndexReader Reader => _reader ??= new QuantumAssetIndexReader(_indexPath);

    void DisposeReader() {
      _reader?.Dispose();
      _reader = null;
    }

    static int Kind(TreeItem item) => item.GetMetadata(GuidColumn).AsInt32();

    /// <summary>
    /// Fills the table from the held index and the errors, keeping the rows that match the search text. Reads the index
    /// only when no read happened yet (a new panel, or after an assembly reload).
    /// </summary>
    void Fill() {
      if (_tree == null) {
        return; // not ready: _Ready fills it
      }
      if (_reader == null) {
        Reader.Refresh();
      }
      ++_refreshCount;
      _tree.Clear();
      var root = _tree.CreateItem();
      var filter = _search.Text.Trim();
      var errorColor = EditorInterface.Singleton.GetEditorTheme().GetColor("error_color", "Editor");
      var total = _errors.Length;
      var shown = 0;
      foreach (var error in _errors) {
        if (Matches(filter, error)) {
          // The whole error, its file first, in one cell drawn across the row's other cells, which stay empty: no other
          // text is drawn over it.
          var item = _tree.CreateItem(root);
          item.SetMetadata(GuidColumn, ErrorRow);
          item.SetText(GuidColumn, error);
          item.SetTooltipText(GuidColumn, error);
          item.SetExpandRight(GuidColumn, true);
          item.SetCustomColor(GuidColumn, errorColor);
          ++shown;
        }
      }
      var index = _reader.Index;
      if (index != null) {
        total += index.AssetGuids.Length + index.ViewGuids.Length;
        for (var i = 0; i < index.AssetGuids.Length; ++i) {
          var guid = new AssetGuid(index.AssetGuids[i]).ToString(false);
          if (Matches(filter, guid, index.AssetTypes[i], index.AssetPaths[i], index.AssetFiles[i])) {
            AddRow(root, AssetRow, guid, index.AssetTypes[i], index.AssetPaths[i], index.AssetFiles[i]);
            ++shown;
          }
        }
        var viewType = typeof(EntityView).FullName;
        for (var i = 0; i < index.ViewGuids.Length; ++i) {
          var guid = new AssetGuid(index.ViewGuids[i]).ToString(false);
          if (Matches(filter, guid, viewType, index.ViewScenes[i])) {
            AddRow(root, ViewRow, guid, viewType, "", index.ViewScenes[i]);
            ++shown;
          }
        }
      }
      var errors = _errors.Length == 1 ? "1 error" : $"{_errors.Length} errors";
      _summary.Text = index == null ? $"No asset index ({errors})" : $"{shown} of {total} rows ({errors})";
      UpdateActions();
    }

    /// <summary>An asset or view row; a cell's tooltip is its text, the type's the full name.</summary>
    void AddRow(TreeItem root, int kind, string guid, string type, string path, string file) {
      var item = _tree.CreateItem(root);
      item.SetMetadata(GuidColumn, kind);
      item.SetText(GuidColumn, guid);
      item.SetTextOverrunBehavior(GuidColumn, TextServer.OverrunBehavior.NoTrimming); // the column fits it
      item.SetText(TypeColumn, ShortTypeName(type));
      item.SetText(PathColumn, path);
      item.SetText(FileColumn, file);
      item.SetTooltipText(GuidColumn, guid);
      item.SetTooltipText(TypeColumn, type);
      item.SetTooltipText(PathColumn, path);
      item.SetTooltipText(FileColumn, file);
    }

    /// <summary>Whether <paramref name="filter"/> is empty or a case-insensitive substring of one of <paramref name="texts"/>.</summary>
    static bool Matches(string filter, params string[] texts) {
      if (filter.Length == 0) {
        return true;
      }
      foreach (var text in texts) {
        if (text.Contains(filter, StringComparison.OrdinalIgnoreCase)) {
          return true;
        }
      }
      return false;
    }

    void UpdateActions() {
      var selected = _tree.GetSelected();
      _copyGuid.Disabled = GuidText(selected) == null;
      _copyPath.Disabled = PathText(selected) == null;
    }

    void OnSearchChanged(string text) {
      Fill();
    }

    void OnItemSelected() {
      UpdateActions();
      if (_tree.GetSelected() is not { } item) {
        return;
      }
      var (file, open) = ClickTarget(item);
      // An error can name a file the editor's file system does not list (deleted, or outside the project).
      if (file == null || EditorInterface.Singleton.GetResourceFilesystem().GetFileType(file).Length == 0) {
        return;
      }
      EditorInterface.Singleton.SelectFile(file);
      if (open) {
        EditorInterface.Singleton.EditResource(ResourceLoader.Load(file));
      }
    }

    void CopyGuid() {
      if (GuidText(_tree.GetSelected()) is { } text) {
        DisplayServer.ClipboardSet(text);
      }
    }

    void CopyPath() {
      if (PathText(_tree.GetSelected()) is { } text) {
        DisplayServer.ClipboardSet(text);
      }
    }

    static void Rebuild() {
      QuantumEditorPlugin.RebuildProjectAssetIndex(reportSummary: true);
    }
  }
}
#endif
