#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using Godot;

  /// <summary>
  /// Picks the type of a component in a <see cref="QuantumComponentList"/> (<c>Components/&lt;i&gt;/__type</c>) by its
  /// component name, as the DSL writes it (<c>PhysicsJoints3D</c>, <c>PlayerLink</c>), and stores the full name of its
  /// prototype, the value the file holds. The button shows the component name, "None" for an element without
  /// a type, or a value that names no component prototype as it is, in the error colour. Pressing it opens a list with
  /// a filter field: the types of <see cref="QuantumComponentList.ComponentTypes"/> whose name contains the typed text,
  /// without those another element of the list already holds (an entity has one component of each type). A click on an
  /// entry, or Enter in the filter for the first entry, stores it. Editor main thread.
  /// </summary>
  [Tool]
  public partial class ComponentTypeProperty : EditorProperty {
    internal const string NoneText = "None";

    readonly Button _button = new() {
      ClipText = true,
      Alignment = HorizontalAlignment.Left,
      SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
    };

    readonly PopupPanel _popup = new();

    readonly LineEdit _filter = new() { PlaceholderText = "Filter components", ClearButtonEnabled = true };

    readonly ItemList _list = new() { CustomMinimumSize = new Vector2(0, 240), SizeFlagsVertical = Control.SizeFlags.ExpandFill };

    /// <summary>The prototypes the list shows, in list order.</summary>
    string[] _shown = Array.Empty<string>();

    /// <summary>Godot creates editor scripts through this constructor, for example after an assembly reload.</summary>
    public ComponentTypeProperty() {
      var column = new VBoxContainer();
      column.AddChild(_filter);
      column.AddChild(_list);
      _popup.AddChild(column);
      AddChild(_button);
      AddChild(_popup);
      AddFocusable(_button);
      // Signals of children, freed with them: C# events are fine here (DEC-082 is about connections we remove).
      _button.Pressed += OpenList;
      _filter.TextChanged += Fill;
      _filter.TextSubmitted += _ => Pick(0);
      _list.ItemClicked += (index, _, button) => {
        if (button == (long)MouseButton.Left) {
          Pick((int)index);
        }
      };
      _list.ItemActivated += index => Pick((int)index);
    }

    /// <summary>The button, for the tests.</summary>
    internal Button Button => _button;

    /// <summary>The filter field, for the tests.</summary>
    internal LineEdit Filter => _filter;

    /// <summary>The list, for the tests.</summary>
    internal ItemList List => _list;

    /// <summary>The popup with the filter and the list, for the tests.</summary>
    internal PopupPanel Popup => _popup;

    public override void _UpdateProperty() {
      var (text, tooltip, error) = Describe(GetEditedObject().Get(GetEditedProperty()).AsString());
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
    /// What the button shows for the stored <paramref name="prototype"/>: "None" for an empty value; the component name,
    /// with the prototype's full name as tooltip; the value itself, an error, when it names no component prototype.
    /// </summary>
    internal static (string Text, string Tooltip, bool Error) Describe(string prototype) {
      if (string.IsNullOrEmpty(prototype)) {
        return (NoneText, "", false);
      }
      var name = QuantumComponentList.ComponentName(prototype);
      return name == null ? (prototype, $"{prototype} is not a component prototype of this project.", true) : (name, prototype, false);
    }

    /// <summary>
    /// The entries the list shows for <paramref name="filter"/>: the types of <see cref="QuantumComponentList.ComponentTypes"/>
    /// whose name contains the text (ignoring case and the surrounding white space), without the prototypes of
    /// <paramref name="taken"/> except <paramref name="current"/>, the element's own type, in name order.
    /// </summary>
    internal static List<(string Name, string Prototype)> Choices(string filter, IReadOnlyCollection<string> taken, string current) {
      var text = filter?.Trim() ?? "";
      return QuantumComponentList.ComponentTypes
        .Where(c => (c.Prototype == current || !taken.Contains(c.Prototype)) && c.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
        .ToList();
    }

    /// <summary>The prototypes the elements of the edited list hold, by full name.</summary>
    HashSet<string> TakenTypes() {
      var taken = new HashSet<string>(StringComparer.Ordinal);
      if (GetEditedObject() is QuantumComponentList list) {
        foreach (var component in list.Components) {
          if (component != null) {
            taken.Add(component.GetType().FullName);
          }
        }
      }
      return taken;
    }

    void OpenList() {
      _filter.Text = "";
      Fill("");
      var position = _button.GetScreenPosition() + new Vector2(0, _button.Size.Y);
      _popup.Popup(new Rect2I((Vector2I)position, new Vector2I((int)_button.Size.X, 0)));
      _filter.GrabFocus();
    }

    void Fill(string filter) {
      var current = GetEditedObject().Get(GetEditedProperty()).AsString();
      var choices = Choices(filter, TakenTypes(), current);
      _shown = choices.Select(c => c.Prototype).ToArray();
      _list.Clear();
      foreach (var (name, prototype) in choices) {
        var item = _list.AddItem(name);
        _list.SetItemTooltip(item, prototype);
        if (prototype == current) {
          _list.Select(item);
        }
      }
    }

    void Pick(int index) {
      if (index < 0 || index >= _shown.Length) {
        return;
      }
      _popup.Hide();
      EmitChanged(GetEditedProperty(), _shown[index]);
    }
  }
}
#endif
