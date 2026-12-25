#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using Godot;

  /// <summary>
  /// Picks the asset an <c>AssetRef</c> or <c>AssetRef&lt;T&gt;</c> refers to, stored as the GUID's int64 value (hint
  /// <see cref="AssetPropertyCodec.AssetRefHintPrefix"/> plus the full name of <c>T</c>). The entries are the index's
  /// assets, by Quantum path, and its baked views, <see cref="EntityView"/> assets without a file, by scene path. The
  /// button shows the entry's path, "None", or the GUID as missing when the index does not list it. Pressing it lists
  /// "None" and the entries whose type is <c>T</c> or derives from it. A single <c>.tres</c> dragged from the FileSystem
  /// dock onto the button is taken when the index lists it with such a type. A single scene is taken when the field
  /// takes views and the index lists a view for it, or when the field takes <see cref="EntityPrototype"/> and the
  /// index's record of the scene has a baked entity prototype; a scene that gives none, or both on a field that takes both, is
  /// refused with a toast saying why. Only the game's asset index is read (DEC-051); asset and scene files are never
  /// loaded. Editor main thread.
  /// </summary>
  [Tool]
  public partial class AssetRefProperty : EditorProperty {
    internal const string NoneText = "None";

    /// <summary>The menu id of "None"; an entry's id is its position in <see cref="_choices"/> plus one.</summary>
    const int NoneId = 0;

    /// <summary>The type of the index's views.</summary>
    static readonly string ViewType = typeof(EntityView).FullName;

    /// <summary>The type of a baked entity prototype, the output of a scene whose root node has a prototype node.</summary>
    static readonly string EntityPrototypeType = typeof(EntityPrototype).FullName;

    /// <summary>The game's asset index, read by every picker and owned by this class (DEC-095).</summary>
    static readonly QuantumAssetIndexReader IndexReader = new(QuantumAssetIndexReader.ProjectIndexPath);

    readonly Button _button = new() {
      ClipText = true,
      Alignment = HorizontalAlignment.Left,
      SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
    };

    readonly PopupMenu _menu = new();

    /// <summary>The full name of the referenced asset type, <c>Quantum.AssetObject</c> for an untyped reference.</summary>
    string _targetType = typeof(AssetObject).FullName;

    /// <summary>The GUIDs the open menu offers, in menu order.</summary>
    long[] _choices = Array.Empty<long>();

    /// <summary>Godot creates editor scripts through this constructor, for example after an assembly reload.</summary>
    public AssetRefProperty() {
      AddChild(_button);
      AddChild(_menu);
      AddFocusable(_button);
      // Signals of children, freed with them: C# events are fine here (DEC-082 is about connections we remove).
      _button.Pressed += OpenMenu;
      _menu.IdPressed += OnIdPressed;
      // A file dragged from the FileSystem dock onto the button (as Godot's own resource picker does).
      _button.SetDragForwarding(new Callable(), Callable.From<Vector2, Variant, bool>(CanDrop), Callable.From<Vector2, Variant>(Drop));
    }

    /// <param name="targetType">The full name of the field's asset type.</param>
    public AssetRefProperty(string targetType) : this() {
      _targetType = targetType;
    }

    /// <summary>The button, for the tests.</summary>
    internal Button Button => _button;

    /// <summary>The menu, for the tests.</summary>
    internal PopupMenu Menu => _menu;

    /// <summary>The game's asset index, <c>res://QuantumUser/QuantumAssetIndex.tres</c>.</summary>
    internal static string IndexPath => QuantumAssetIndexReader.ProjectIndexPath;

    public override void _UpdateProperty() {
      var (text, tooltip, error) = Describe(LoadIndex(), _targetType, GetEditedObject().Get(GetEditedProperty()).AsInt64());
      _button.Text = text;
      _button.TooltipText = tooltip;
      if (error) {
        _button.AddThemeColorOverride("font_color", GetThemeColor("error_color", "Editor"));
      } else {
        _button.RemoveThemeColorOverride("font_color");
      }
    }

    public override void _SetReadOnly(bool readOnly) {
      _button.Disabled = readOnly;
    }

    /// <summary>
    /// What the button shows for <paramref name="guid"/> in a field of the type <paramref name="targetType"/> (a full
    /// name): "None" for 0; the entry's path, followed by "(not a <c>T</c>)" and marked as an error when its type is not
    /// accepted; "Missing (GUID)", an error, when <paramref name="index"/> (null: none) lists neither an asset nor a view
    /// with that GUID. The tooltip names the file (a view's scene), the type and the GUID.
    /// </summary>
    internal static (string Text, string Tooltip, bool Error) Describe(QuantumAssetIndex index, string targetType, long guid) {
      if (guid == 0) {
        return (NoneText, "", false);
      }
      var guidText = new AssetGuid(guid).ToString(false);
      if (!TryFindEntry(index, guid, out var path, out var file, out var type)) {
        return ($"Missing ({guidText})", $"The asset index has no asset or view with the GUID {guidText}.", true);
      }
      var accepted = AcceptedTypes(targetType).Contains(type);
      return (accepted ? path : $"{path} (not a {targetType})", $"{file}\n{type}, GUID {guidText}", !accepted);
    }

    /// <summary>
    /// The entries of <paramref name="index"/> whose type is <paramref name="targetType"/> (a full name) or derives from
    /// it, as GUID and path, ordered by path: assets by Quantum path, and views by scene path when the type accepts
    /// <see cref="EntityView"/>.
    /// </summary>
    internal static List<(long Guid, string Path)> Choices(QuantumAssetIndex index, string targetType) {
      var accepted = AcceptedTypes(targetType);
      var choices = new List<(long Guid, string Path)>();
      for (var i = 0; i < index.AssetGuids.Length; ++i) {
        if (accepted.Contains(index.AssetTypes[i])) {
          choices.Add((index.AssetGuids[i], index.AssetPaths[i]));
        }
      }
      if (accepted.Contains(ViewType)) {
        for (var i = 0; i < index.ViewGuids.Length; ++i) {
          choices.Add((index.ViewGuids[i], index.ViewScenes[i]));
        }
      }
      choices.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));
      return choices;
    }

    /// <summary>
    /// The GUID of a file dragged from the FileSystem dock: <paramref name="data"/> is Godot's file drag data
    /// (<c>{ "type": "files", "files": [path] }</c>) with exactly one file, which <paramref name="index"/> lists as an
    /// asset whose type is <paramref name="targetType"/> or derives from it, or a scene that gives exactly one entry the
    /// field takes (<see cref="ResolveScene"/>): its view, when that type accepts <see cref="EntityView"/>, or its baked
    /// entity prototype, when it accepts <see cref="EntityPrototype"/>. False for anything else: another kind of drag, several
    /// files, a file the index does not list, an asset of another type, a scene that gives no entry or two. The file is
    /// never loaded.
    /// </summary>
    internal static bool TryGetDroppedGuid(Variant data, QuantumAssetIndex index, string targetType, out long guid) {
      guid = 0;
      if (index == null || !TryGetDroppedFile(data, out var path)) {
        return false;
      }
      var accepted = AcceptedTypes(targetType);
      var asset = Array.IndexOf(index.AssetFiles, path);
      if (asset >= 0) {
        if (!accepted.Contains(index.AssetTypes[asset])) {
          return false;
        }
        guid = index.AssetGuids[asset];
        return true;
      }
      return QuantumSceneBaker.IsSceneFile(path) && ResolveScene(path, index, accepted, out guid) == null && guid != 0;
    }

    /// <summary>
    /// Why a single scene file (<see cref="QuantumSceneBaker.IsSceneFile"/>) dragged onto a field of the type
    /// <paramref name="targetType"/>, which accepts <see cref="EntityView"/> or <see cref="EntityPrototype"/>, cannot be
    /// taken (<see cref="ResolveScene"/>): <paramref name="index"/> (null: none) gives no entry the field takes for it,
    /// or a view and an entity prototype on a field that takes both. Null for anything else, including a scene that gives one entry
    /// and every drop on a field that takes neither.
    /// </summary>
    internal static string SceneRefusal(Variant data, QuantumAssetIndex index, string targetType) {
      if (!TryGetDroppedFile(data, out var path) || !QuantumSceneBaker.IsSceneFile(path)) {
        return null;
      }
      return ResolveScene(path, index, AcceptedTypes(targetType), out _);
    }

    /// <summary>The message for a dropped <paramref name="scene"/> that the index does not list as a view.</summary>
    internal static string NotAViewMessage(string scene) {
      return $"{scene} is not a baked view. A scene is a view when its root node, or exactly one child of the root, is a "
        + "QuantumEntityView; saving the scene bakes it.";
    }

    /// <summary>The message for a dropped <paramref name="scene"/> whose record in the index has no baked entity prototype.</summary>
    internal static string NotAnEntityPrototypeMessage(string scene) {
      return $"{scene} is not a baked entity prototype scene. A scene is an entity prototype scene when its root node has a "
        + "QuantumEntityPrototype child; saving the scene bakes it.";
    }

    /// <summary>The message for a dropped <paramref name="scene"/> that the index lists as neither, on a field that takes views and entity prototypes.</summary>
    internal static string NeitherViewNorEntityPrototypeMessage(string scene) {
      return $"{scene} is neither a baked view nor a baked entity prototype scene. A scene is a view when its root node, or "
        + "exactly one child of the root, is a QuantumEntityView, and an entity prototype scene when its root node has a "
        + "QuantumEntityPrototype child; saving the scene bakes it.";
    }

    /// <summary>
    /// The message for a dropped <paramref name="scene"/> that is both a view and the entity prototype with the Quantum
    /// path <paramref name="prototype"/>, on a field that takes both.
    /// </summary>
    internal static string ViewAndEntityPrototypeMessage(string scene, string prototype) {
      return $"{scene} is both a view (listed as {scene}) and an entity prototype (listed as {prototype}), and this field takes either: "
        + "pick the one you mean from the field's menu.";
    }

    /// <summary>
    /// What a dropped <paramref name="scene"/> gives a field that takes the types <paramref name="accepted"/>: its view
    /// (the index's Views section) when they include <see cref="EntityView"/>, and its baked entity prototype
    /// (<see cref="FindEntityPrototype"/>) when they include <see cref="EntityPrototype"/>. Exactly one of them: its GUID in
    /// <paramref name="guid"/> and null. None, or both: 0 and the message saying why. A field that takes neither: 0 and
    /// null. <paramref name="index"/> may be null (no index).
    /// </summary>
    static string ResolveScene(string scene, QuantumAssetIndex index, HashSet<string> accepted, out long guid) {
      guid = 0;
      var takesViews = accepted.Contains(ViewType);
      var takesPrototypes = accepted.Contains(EntityPrototypeType);
      if (!takesViews && !takesPrototypes) {
        return null;
      }
      var view = takesViews && index != null ? Array.IndexOf(index.ViewScenes, scene) : -1;
      var prototype = takesPrototypes && index != null ? FindEntityPrototype(index, scene) : -1;
      if (view >= 0 && prototype >= 0) {
        return ViewAndEntityPrototypeMessage(scene, index.AssetPaths[prototype]);
      }
      if (view >= 0) {
        guid = index.ViewGuids[view];
        return null;
      }
      if (prototype >= 0) {
        guid = index.AssetGuids[prototype];
        return null;
      }
      return takesViews && takesPrototypes ? NeitherViewNorEntityPrototypeMessage(scene) : takesViews ? NotAViewMessage(scene) : NotAnEntityPrototypeMessage(scene);
    }

    /// <summary>
    /// The position in the Assets section of <paramref name="index"/> of the baked entity prototype of <paramref name="scene"/>:
    /// the first output of the scene's record (Scenes section) that the Assets section lists as an
    /// <see cref="EntityPrototype"/> (an entity prototype scene bakes to one); -1 when the index has no record of the scene or the
    /// record no such output. <paramref name="index"/> is consistent (<see cref="QuantumAssetIndex.IsConsistent"/>).
    /// </summary>
    static int FindEntityPrototype(QuantumAssetIndex index, string scene) {
      var record = Array.IndexOf(index.ScenePaths, scene);
      if (record < 0) {
        return -1;
      }
      var start = 0;
      for (var i = 0; i < record; ++i) {
        start += index.SceneOutputCounts[i];
      }
      for (var output = start; output < start + index.SceneOutputCounts[record]; ++output) {
        var asset = Array.IndexOf(index.AssetGuids, index.SceneOutputs[output]);
        if (asset >= 0 && index.AssetTypes[asset] == EntityPrototypeType) {
          return asset;
        }
      }
      return -1;
    }

    /// <summary>
    /// Whether the button takes <paramref name="data"/>: a file <see cref="TryGetDroppedGuid"/> takes, or a scene that
    /// <see cref="SceneRefusal"/> refuses with a message, which <see cref="Drop"/> shows. Never while read-only.
    /// </summary>
    internal bool CanDrop(Vector2 atPosition, Variant data) {
      if (IsReadOnly()) {
        return false;
      }
      var index = LoadIndex();
      return TryGetDroppedGuid(data, index, _targetType, out _) || SceneRefusal(data, index, _targetType) != null;
    }

    /// <summary>Stores the dropped asset's, view's or entity prototype's GUID, as picking it from the menu does, or shows why a scene is refused.</summary>
    internal void Drop(Vector2 atPosition, Variant data) {
      if (IsReadOnly()) {
        return;
      }
      var index = LoadIndex();
      if (TryGetDroppedGuid(data, index, _targetType, out var guid)) {
        EmitChanged(GetEditedProperty(), guid);
      } else if (SceneRefusal(data, index, _targetType) is { } refusal) {
        EditorInterface.Singleton.GetEditorToaster().PushToast(refusal, EditorToaster.Severity.Warning);
      }
    }

    /// <summary>The one file of Godot's file drag data (<c>{ "type": "files", "files": [path] }</c>); false for anything else.</summary>
    static bool TryGetDroppedFile(Variant data, out string path) {
      path = null;
      if (data.VariantType != Variant.Type.Dictionary) {
        return false;
      }
      var drag = data.AsGodotDictionary();
      if (!drag.TryGetValue("type", out var kind) || kind.VariantType != Variant.Type.String || kind.AsString() != "files"
        || !drag.TryGetValue("files", out var files) || files.VariantType is not (Variant.Type.PackedStringArray or Variant.Type.Array)) {
        return false;
      }
      var paths = files.AsStringArray();
      if (paths.Length != 1) {
        return false;
      }
      path = paths[0];
      return true;
    }

    /// <summary>
    /// The index entry with the GUID <paramref name="guid"/>: an asset's Quantum path, file and type, else a view's scene
    /// path (as path and file) and <see cref="EntityView"/>. False when <paramref name="index"/> is null or lists neither.
    /// </summary>
    static bool TryFindEntry(QuantumAssetIndex index, long guid, out string path, out string file, out string type) {
      if (index != null) {
        var asset = Array.IndexOf(index.AssetGuids, guid);
        if (asset >= 0) {
          (path, file, type) = (index.AssetPaths[asset], index.AssetFiles[asset], index.AssetTypes[asset]);
          return true;
        }
        var view = Array.IndexOf(index.ViewGuids, guid);
        if (view >= 0) {
          (path, file, type) = (index.ViewScenes[view], index.ViewScenes[view], ViewType);
          return true;
        }
      }
      (path, file, type) = (null, null, null);
      return false;
    }

    /// <summary>
    /// The full names of the concrete asset types assignable to the asset type named <paramref name="targetType"/>. The
    /// name is compared with the base types of the type table's types up to <see cref="AssetObject"/>, never resolved by
    /// <see cref="Type.GetType(string)"/>; a name that is not an asset type accepts nothing.
    /// </summary>
    static HashSet<string> AcceptedTypes(string targetType) {
      return new HashSet<string>(
        AssetPropertyCodec.TypeTable.GetConcreteTypes(typeof(AssetObject)).Where(t => IsOrDerivesFrom(t, targetType)).Select(t => t.FullName),
        StringComparer.Ordinal);
    }

    static bool IsOrDerivesFrom(Type type, string baseName) {
      for (var t = type; t != null && typeof(AssetObject).IsAssignableFrom(t); t = t.BaseType) {
        if (t.FullName == baseName) {
          return true;
        }
      }
      return false;
    }

    /// <summary>
    /// The game's asset index as the file holds it now, or null when there is none or its arrays do not line up (a bad
    /// merge; the builder writes it again). The file is read on every call and loaded again only when its bytes changed
    /// (<see cref="QuantumAssetIndexReader"/>, which owns the instance). Callers keep no reference.
    /// </summary>
    static QuantumAssetIndex LoadIndex() {
      IndexReader.Refresh();
      return IndexReader.Index;
    }

    void OpenMenu() {
      var current = GetEditedObject().Get(GetEditedProperty()).AsInt64();
      var index = LoadIndex();
      var choices = index == null ? new List<(long Guid, string Path)>() : Choices(index, _targetType);
      _choices = choices.Select(c => c.Guid).ToArray();
      _menu.Clear();
      _menu.AddRadioCheckItem(NoneText, NoneId);
      _menu.SetItemChecked(0, current == 0);
      for (var i = 0; i < choices.Count; ++i) {
        _menu.AddRadioCheckItem(choices[i].Path, i + 1);
        _menu.SetItemChecked(i + 1, choices[i].Guid == current);
      }
      var position = _button.GetScreenPosition() + new Vector2(0, _button.Size.Y);
      _menu.Popup(new Rect2I((Vector2I)position, new Vector2I((int)_button.Size.X, 0)));
    }

    void OnIdPressed(long id) {
      if (id == NoneId) {
        EmitChanged(GetEditedProperty(), 0L);
      } else if (id > 0 && id <= _choices.Length) {
        EmitChanged(GetEditedProperty(), _choices[id - 1]);
      }
    }
  }
}
#endif
