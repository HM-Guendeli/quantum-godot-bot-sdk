#if TOOLS
namespace Quantum.BotSDK.Editor {
  using Godot;

  /// <summary>The colours of the graph editor.</summary>
  static class BotStyle {
    public static readonly Color State = new("3d6b8c");
    public static readonly Color DefaultState = new("b5742a");
    public static readonly Color Set = new("5b5f97");
    public static readonly Color Any = new("8a4f7d");
    public static readonly Color Portal = new("4a7a6d");
    public static readonly Color Entry = new("565c66");
    public static readonly Color Action = new("2f6f4f");
    public static readonly Color Decision = new("8c5a2b");
    public static readonly Color Function = new("6a4c93");
    public static readonly Color Composite = new("4b5a8a");
    public static readonly Color Leaf = new("2f6f4f");
    public static readonly Color Decorator = new("2c6e8f");
    public static readonly Color Service = new("7a6a35");
    public static readonly Color Consideration = new("4f5f8f");
    public static readonly Color Curve = new("7a5a2f");
    public static readonly Color CurveLine = new("9be564");
    public static readonly Color Missing = new("9b2c2c");

    public static readonly Color Comment = new("5d7f6e80");
    public static readonly Color CommentText = new("b9d8c8");
    public static readonly Color Sticky = new("9a7d2e");

    public static readonly Color FlowPort = new("d8dee9");
    public static readonly Color OpenPort = new("7a8290");
    public static readonly Color Muted = new("4a4f59");
    public static readonly Color DecisionPort = new("e8a35c");
    public static readonly Color ActionPort = new("7fd1a0");
    public static readonly Color DecoratorPort = new("7cc8ec");
    public static readonly Color ServicePort = new("e6cf73");

    public static Color Of(BotVariableScope scope) => scope switch {
      BotVariableScope.Constant => new Color("4f6d7a"),
      BotVariableScope.Blackboard => new Color("35495e"),
      BotVariableScope.Config => new Color("7a6a35"),
      _ => new Color("8c3d57"),
    };

    public static readonly Color Active = new("ffd24a");
    public static readonly Color Success = new("6ee07a");
    public static readonly Color Failure = new("ff5c5c");
    public static readonly Color Abort = new("c77dff");

    /// <summary>The colour of what an agent does at a node.</summary>
    public static Color Of(BotDebugStatus status) => status switch {
      BotDebugStatus.Active => Active,
      BotDebugStatus.Success => Success,
      BotDebugStatus.Failure => Failure,
      BotDebugStatus.Abort => Abort,
      _ => Colors.Transparent,
    };

    /// <summary>The colour of a value port, by the type of the value.</summary>
    public static Color OfValue(string type) => type switch {
      "Int32" or "Int" => new Color("6fb7ff"),
      "Byte" => new Color("5c9ad6"),
      "FP" => new Color("9be564"),
      "Boolean" or "Bool" => new Color("ff7b7b"),
      "String" => new Color("ffd166"),
      "FPVector2" or "FPVector3" => new Color("ffb3f0"),
      "EntityRef" => new Color("7ee0d6"),
      "Key" => new Color("ffffff"),
      _ => new Color("c3a6ff"),
    };

    /// <summary>Where a popup must open to be at a point of a control: popups may be windows of their own or part of the editor's.</summary>
    public static Vector2I PopupPosition(Control control, Vector2 point) {
      return (Vector2I)((control.GetViewport().IsEmbeddingSubwindows() ? control.GetGlobalTransformWithCanvas() : control.GetScreenTransform()) * point);
    }

    /// <summary>Colours the title bar of a node. The rest of the style is the editor theme's.</summary>
    public static void SetTitleColor(GraphNode node, Color color) {
      foreach (var (name, shade) in new[] { ("titlebar", color), ("titlebar_selected", color.Lightened(0.25f)) }) {
        if (node.GetThemeStylebox(name).Duplicate() is StyleBoxFlat box) {
          box.BgColor = shade;
          node.AddThemeStyleboxOverride(name, box);
        }
      }
    }
  }
}
#endif
