#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using Godot;

  /// <summary>Edits the key and type of a blackboard entry on one line.</summary>
  [Tool]
  public partial class BotEntryProperty : EditorProperty {
    static readonly AIBlackboardValueType[] Types = Enum.GetValues<AIBlackboardValueType>();

    readonly LineEdit _key = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill, PlaceholderText = "Key" };
    readonly OptionButton _type = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill, FitToLongestItem = false, ClipText = true };
    readonly string _keyPath = "";
    readonly string _typePath = "";

    /// <summary>Godot creates editor scripts through this constructor.</summary>
    public BotEntryProperty() {
      var row = new HBoxContainer();
      row.AddChild(_key);
      row.AddChild(_type);
      AddChild(row);
      AddFocusable(_key);
      AddFocusable(_type);
      foreach (var type in Types) {
        _type.AddItem(type.ToString());
      }
      _key.TextSubmitted += _ => Commit();
      _key.FocusExited += Commit;
      _type.ItemSelected += index => EmitChanged(_typePath, (long)Types[index]);
    }

    public BotEntryProperty(string keyPath, string typePath) : this() {
      (_keyPath, _typePath) = (keyPath, typePath);
    }

    void Commit() {
      if (GetEditedObject() is { } asset && asset.Get(_keyPath).AsString() != _key.Text) {
        EmitChanged(_keyPath, _key.Text);
      }
    }

    public override void _UpdateProperty() {
      _key.Text = GetEditedObject().Get(_keyPath).AsString();
      _type.Selected = Array.IndexOf(Types, (AIBlackboardValueType)GetEditedObject().Get(_typePath).AsInt64());
    }

    public override void _SetReadOnly(bool readOnly) {
      _key.Editable = !readOnly;
      _type.Disabled = readOnly;
    }
  }
}
#endif
