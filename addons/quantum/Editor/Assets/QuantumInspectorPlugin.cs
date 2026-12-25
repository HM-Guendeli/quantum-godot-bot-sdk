#if TOOLS
namespace Quantum.Editor {
  using System;
  using Godot;

  /// <summary>
  /// The inspector editors for the three Quantum field kinds Godot's default inspector cannot edit (DEC-049): an
  /// <c>INT</c> property with the hint string <see cref="AssetPropertyCodec.FpHint"/> gets an <see cref="FpProperty"/>,
  /// <see cref="AssetPropertyCodec.GuidHint"/> a <see cref="GuidProperty"/>, <see cref="AssetPropertyCodec.AssetRefHintPrefix"/>
  /// plus a type name an <see cref="AssetRefProperty"/>. The codec gives its properties these hints, and a plain
  /// <c>[Export(PropertyHint.None, "quantum_fp")] long</c> on any node or resource gets the same editor, so every object
  /// is handled. Every other property keeps Godot's default editor. Godot's array editor creates the editor of each
  /// element through the inspector plugins (with no object), so the elements of a packed array whose <c>TypeString</c>
  /// hint names one of these hints get the same editors. The type of each component of a <see cref="QuantumComponentList"/>
  /// gets a <see cref="ComponentTypeProperty"/>, which picks it by component name. Added and removed by
  /// <see cref="QuantumEditorPlugin"/>. Editor main thread.
  /// </summary>
  [Tool]
  public partial class QuantumInspectorPlugin : EditorInspectorPlugin {
    public override bool _CanHandle(GodotObject @object) => true;

    public override bool _ParseProperty(GodotObject @object, Variant.Type type, string name, PropertyHint hintType, string hintString,
      PropertyUsageFlags usageFlags, bool wide) {
      if (@object is QuantumComponentList && type == Variant.Type.String && QuantumComponentList.IsElementType(name)) {
        AddPropertyEditor(name, new ComponentTypeProperty());
        return true;
      }
      if (type != Variant.Type.Int || hintType != PropertyHint.None) {
        return false;
      }
      if (hintString == AssetPropertyCodec.FpHint) {
        AddPropertyEditor(name, new FpProperty());
        return true;
      }
      if (hintString == AssetPropertyCodec.GuidHint) {
        AddPropertyEditor(name, new GuidProperty());
        return true;
      }
      if (hintString.StartsWith(AssetPropertyCodec.AssetRefHintPrefix, StringComparison.Ordinal)) {
        AddPropertyEditor(name, new AssetRefProperty(hintString.Substring(AssetPropertyCodec.AssetRefHintPrefix.Length)));
        return true;
      }
      return false;
    }
  }
}
#endif
