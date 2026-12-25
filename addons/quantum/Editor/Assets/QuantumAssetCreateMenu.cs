#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using Godot;

  /// <summary>
  /// "Create New → Quantum Asset" in the FileSystem dock's context menu (DEC-011, DEC-048): one entry per concrete
  /// <see cref="AssetObject"/> type of <see cref="AssetPropertyCodec.TypeTable"/>, grouped by base type as Unity's
  /// "Create → Quantum → Asset..." groups them, without <see cref="EntityView"/> (a view comes only from a baked scene,
  /// DEC-036) and obsolete types. An entry writes <c>&lt;TypeName&gt;.tres</c> with a new GUID and Quantum's defaults into the
  /// folder, never over an existing file, indexes it at once, selects it in the dock and opens it in the inspector.
  /// Added and removed by <see cref="QuantumEditorPlugin"/>. Editor main thread.
  /// </summary>
  [Tool]
  public partial class QuantumAssetCreateMenu : EditorContextMenuPlugin {
    /// <summary>The submenu's name in "Create New".</summary>
    internal const string MenuName = "Quantum Asset";

    public override void _PopupMenu(string[] paths) {
      // Godot frees the submenu on every popup, with its signal connections, so a new one is made each time.
      AddContextSubmenuItem(MenuName, BuildMenu(paths.Length > 0 ? paths[0] : "res://"));
    }

    /// <summary>The asset types the menu offers, ordered by full name.</summary>
    internal static IReadOnlyList<Type> AssetTypes() {
      return AssetPropertyCodec.TypeTable.GetConcreteTypes(typeof(AssetObject))
        .Where(t => t != typeof(EntityView) && !t.IsDefined(typeof(ObsoleteAttribute), false))
        .ToList();
    }

    /// <summary>
    /// The "Quantum Asset" menu for <paramref name="folder"/>. An item's id is its type's position in
    /// <see cref="AssetTypes"/>; group submenus are children of their menu.
    /// </summary>
    internal static PopupMenu BuildMenu(string folder) {
      var types = AssetTypes();
      var menu = new PopupMenu();
      AddGroup(menu, types, typeof(AssetObject), types, folder);
      return menu;
    }

    /// <summary>
    /// Writes a new asset of <paramref name="type"/> to <c>&lt;folder&gt;/&lt;TypeName&gt;.tres</c>, or
    /// <c>&lt;TypeName&gt;2.tres</c>, <c>3</c>, ... when that file exists, tells the editor's file system and rebuilds the
    /// game's asset index. Returns the path, or null after reporting a failed save.
    /// </summary>
    internal static string CreateAsset(string folder, Type type) {
      var prefix = folder.EndsWith('/') ? folder : folder + "/";
      var path = $"{prefix}{type.Name}.tres";
      for (var n = 2; FileAccess.FileExists(path); ++n) {
        path = $"{prefix}{type.Name}{n}.tres";
      }
      using (var asset = QuantumAsset.Create(type)) {
        var error = ResourceSaver.Save(asset, path);
        if (error != Error.Ok) {
          GD.PushError($"Quantum: cannot create {path}: {error}.");
          return null;
        }
      }
      EditorInterface.Singleton.GetResourceFilesystem().UpdateFile(path);
      QuantumEditorPlugin.RebuildProjectAssetIndex(reportSummary: false);
      return path;
    }

    /// <summary>
    /// Unity's grouping (<c>QuantumEditorMenuCreateAssets.GroupByBaseTypes</c>): <paramref name="members"/> are grouped by
    /// their base type right below <paramref name="baseType"/>, ordered by name; a group that is one type without
    /// subtypes is an item, any other group a submenu grouped the same way below its type.
    /// </summary>
    static void AddGroup(PopupMenu menu, IEnumerable<Type> members, Type baseType, IReadOnlyList<Type> all, string folder) {
      var groups = members
        .GroupBy(t => t == baseType ? t : TypeBelow(t, baseType))
        .OrderBy(g => g.Key.Name, StringComparer.OrdinalIgnoreCase);
      foreach (var group in groups) {
        var types = group.ToList();
        if (types.Count == 1 && types[0] == group.Key) {
          menu.AddItem(group.Key.Name, IndexOf(all, group.Key));
          menu.SetItemTooltip(menu.ItemCount - 1, group.Key.FullName);
        } else {
          var submenu = new PopupMenu();
          AddGroup(submenu, types, group.Key, all, folder);
          menu.AddSubmenuNodeItem(group.Key.Name, submenu);
          menu.SetItemTooltip(menu.ItemCount - 1, group.Key.FullName);
        }
      }
      // A menu Godot frees with its connections: a C# event is fine here (DEC-082 is about connections we remove).
      menu.IdPressed += id => CreateAndShow(folder, all[(int)id]);
    }

    /// <summary>The base type of <paramref name="type"/> (or the type itself) whose own base is <paramref name="baseType"/>.</summary>
    static Type TypeBelow(Type type, Type baseType) {
      while (type.BaseType != baseType) {
        type = type.BaseType;
      }
      return type;
    }

    static int IndexOf(IReadOnlyList<Type> types, Type type) {
      for (var i = 0; i < types.Count; ++i) {
        if (types[i] == type) {
          return i;
        }
      }
      throw new ArgumentException($"{type.FullName} is not offered", nameof(type));
    }

    static void CreateAndShow(string folder, Type type) {
      var path = CreateAsset(folder, type);
      if (path != null) {
        EditorInterface.Singleton.SelectFile(path);
        EditorInterface.Singleton.EditResource(ResourceLoader.Load(path));
      }
    }
  }
}
#endif
