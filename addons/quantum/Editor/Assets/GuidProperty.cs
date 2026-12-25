#if TOOLS
namespace Quantum.Editor {
  using System.Globalization;
  using Godot;

  /// <summary>
  /// Shows an <c>AssetGuid</c> stored as its int64 value (hint <see cref="AssetPropertyCodec.GuidHint"/>) read-only, in
  /// Quantum's text form with the stored number as the tooltip, and offers "New", which stores
  /// <see cref="AssetGuid.NewGuid"/>: the way to fix a duplicate GUID reported by the index or the baker. Editor main
  /// thread.
  /// </summary>
  [Tool]
  public partial class GuidProperty : EditorProperty {
    readonly LineEdit _text = new() { Editable = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    readonly Button _new = new() { Text = "New", TooltipText = "Store a new random GUID." };

    public GuidProperty() {
      var row = new HBoxContainer();
      row.AddChild(_text);
      row.AddChild(_new);
      AddChild(row);
      AddFocusable(_text);
      AddFocusable(_new);
      _new.Pressed += () => EmitChanged(GetEditedProperty(), AssetGuid.NewGuid().Value);  // a child's signal, freed with it
    }

    /// <summary>The "New" button, for the tests.</summary>
    internal Button NewButton => _new;

    /// <summary>The GUID text, for the tests.</summary>
    internal LineEdit TextField => _text;

    public override void _UpdateProperty() {
      var value = GetEditedObject().Get(GetEditedProperty()).AsInt64();
      _text.Text = new AssetGuid(value).ToString(false);
      _text.TooltipText = value.ToString(CultureInfo.InvariantCulture);
    }

    public override void _SetReadOnly(bool readOnly) {
      _new.Disabled = readOnly;
    }
  }
}
#endif
