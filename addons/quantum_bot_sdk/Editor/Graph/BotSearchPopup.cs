#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using Godot;

  /// <summary>The list of nodes to add, with a search field. Enter takes the best match.</summary>
  [Tool]
  public partial class BotSearchPopup : PopupPanel {
    readonly LineEdit _text = new() { PlaceholderText = "Search nodes", ClearButtonEnabled = true };
    readonly Tree _tree = new() { HideRoot = true, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    List<BotNodeChoice> _choices = new();

    /// <summary>The choices in the tree, by the index stored in its items.</summary>
    List<BotNodeChoice> _shown = new();
    Action<BotNodeChoice> _picked;
    Func<IEnumerable<BotNodeChoice>, string, List<BotNodeChoice>> _find = BotNodeChoice.Search;

    public BotSearchPopup() {
      var box = new VBoxContainer();
      box.AddChild(_text);
      box.AddChild(_tree);
      AddChild(box);
      _text.TextChanged += _ => Fill();
      _text.TextSubmitted += _ => Pick();
      _text.GuiInput += OnTextInput;
      _tree.ItemActivated += Pick;
      _tree.ItemMouseSelected += (_, button) => {
        if (button == (long)MouseButton.Left) {
          Pick();
        }
      };
    }

    /// <param name="find">How to search. By name when it is left out.</param>
    public void Open(Vector2I position, List<BotNodeChoice> choices, Action<BotNodeChoice> picked, Func<IEnumerable<BotNodeChoice>, string, List<BotNodeChoice>> find = null,
      string hint = "Search nodes", float width = 0) {
      _find = find ?? BotNodeChoice.Search;
      _text.PlaceholderText = hint;
      _choices = choices;
      _picked = picked;
      _text.Text = "";
      Fill();
      Popup(new Rect2I(position, (Vector2I)new Vector2(Mathf.Max(width, 300 * EditorInterface.Singleton.GetEditorScale()), 380 * EditorInterface.Singleton.GetEditorScale())));
      _text.GrabFocus();
    }

    void Fill() {
      _tree.Clear();
      var root = _tree.CreateItem();
      var isSearch = _text.Text.Trim().Length > 0;
      _shown = isSearch ? _find(_choices, _text.Text) : _choices;
      var categories = new Dictionary<string, TreeItem>();
      for (var i = 0; i < _shown.Count; ++i) {
        var choice = _shown[i];
        var item = _tree.CreateItem(isSearch ? root : Category(root, categories, choice.Category));
        item.SetText(0, isSearch ? $"{choice.Name}  ({choice.Category})" : choice.Name);
        item.SetTooltipText(0, choice.Tooltip);
        item.SetMetadata(0, i);
        if (i == 0) {
          item.Select(0);
        }
      }
      if (_shown.Count == 0) {
        var item = _tree.CreateItem(root);
        item.SetText(0, "Nothing found");
        item.SetSelectable(0, false);
      }
    }

    TreeItem Category(TreeItem root, Dictionary<string, TreeItem> categories, string path) {
      if (categories.TryGetValue(path, out var item)) {
        return item;
      }
      var parts = path.Split('/');
      item = _tree.CreateItem(parts.Length == 1 ? root : Category(root, categories, string.Join('/', parts.SkipLast(1))));
      item.SetText(0, parts[^1]);
      item.SetSelectable(0, false);
      item.SetCustomColor(0, GetThemeColor("accent_color", "Editor"));
      return categories[path] = item;
    }

    /// <summary>The arrow keys move through the list while the search field has the focus.</summary>
    void OnTextInput(InputEvent input) {
      if (input is not InputEventKey { Pressed: true, Keycode: Key.Up or Key.Down } key) {
        return;
      }
      _text.AcceptEvent();
      var item = _tree.GetSelected();
      do {
        item = key.Keycode == Key.Down ? item?.GetNextVisible() : item?.GetPrevVisible();
      } while (item != null && !item.IsSelectable(0));
      if (item != null) {
        item.Select(0);
        _tree.ScrollToItem(item);
      }
    }

    void Pick() {
      if (_tree.GetSelected() is { } item && item.GetMetadata(0) is { VariantType: Variant.Type.Int } index) {
        Hide();
        _picked?.Invoke(_shown[index.AsInt32()]);
      }
    }
  }
}
#endif
