#if TOOLS
namespace Quantum.Editor {
  using Godot;

  /// <summary>
  /// "Create New → Quantum Scene" in the FileSystem dock's context menu, the counterpart of Unity's entity items of
  /// "GameObject → Quantum": the <c>2D</c> and <c>3D</c> submenus and "Node (No Transform) Entity" (<see cref="QuantumSceneTemplates"/>).
  /// An item writes its entity prototype scene into the folder, never over an existing file, bakes it, selects it in the
  /// dock and opens it. Added and removed by <see cref="QuantumEditorPlugin"/>. Editor main thread.
  /// </summary>
  [Tool]
  public partial class QuantumSceneCreateMenu : EditorContextMenuPlugin {
    /// <summary>The submenu's name in "Create New".</summary>
    internal const string MenuName = "Quantum Scene";

    public override void _PopupMenu(string[] paths) {
      // Godot frees the submenu on every popup, with its signal connections, so a new one is made each time.
      AddContextSubmenuItem(MenuName, BuildMenu(paths.Length > 0 ? paths[0] : "res://"));
    }

    /// <summary>
    /// The "Quantum Scene" menu for <paramref name="folder"/>: an item per template, its id the template's position in
    /// <see cref="QuantumSceneTemplates.All"/>, in the template's submenu, each submenu where its first item is.
    /// </summary>
    internal static PopupMenu BuildMenu(string folder) {
      var templates = QuantumSceneTemplates.All;
      var menu = new PopupMenu();
      for (var i = 0; i < templates.Count; ++i) {
        var template = templates[i];
        var parent = template.Submenu == null ? menu : Submenu(menu, template.Submenu, folder);
        parent.AddItem(template.Label, i);
        parent.SetItemTooltip(parent.ItemCount - 1, template.Description);
      }
      Connect(menu, folder);
      return menu;
    }

    /// <summary>The submenu <paramref name="name"/> of <paramref name="menu"/>, added at its end when it is not there yet.</summary>
    static PopupMenu Submenu(PopupMenu menu, string name, string folder) {
      for (var i = 0; i < menu.ItemCount; ++i) {
        if (menu.GetItemText(i) == name && menu.GetItemSubmenuNode(i) is { } existing) {
          return existing;
        }
      }
      var submenu = new PopupMenu();
      Connect(submenu, folder);
      menu.AddSubmenuNodeItem(name, submenu);
      return submenu;
    }

    static void Connect(PopupMenu menu, string folder) {
      // A menu Godot frees with its connections: a C# event is fine here (DEC-082 is about connections we remove).
      menu.IdPressed += id => {
        var path = QuantumSceneTemplates.CreateScene(folder, QuantumSceneTemplates.All[(int)id]);
        if (path != null) {
          EditorInterface.Singleton.SelectFile(path);
          EditorInterface.Singleton.OpenSceneFromPath(path);
        }
      };
    }
  }
}
#endif
