#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System.Linq;
  using Godot;

  /// <summary>The nodes of behaviour trees. Their tree ports are at the top and at the bottom.</summary>
  public partial class BotGraphNode {
    const float TreePortRadius = 5;

    Label _order;

    /// <summary>Whether this node is drawn as part of a tree.</summary>
    public bool IsInTree { get; private set; }

    // ---- ports ----

    /// <summary>Whether a port is drawn at the top or bottom.</summary>
    public bool IsTreePort(int port, bool isOutput) {
      var slots = isOutput ? OutputSlots : InputSlots;
      return IsInTree && port < slots.Count && slots[port] == (isOutput ? BotSlots.Children : BotSlots.In);
    }

    /// <summary>
    /// Where the tree port of a side is, from the node's corner and before zooming: for Godot, and as it is drawn. False
    /// when the node has none.
    /// </summary>
    public bool TryGetTreePort(bool isOutput, out Vector2 known, out Vector2 drawn) {
      // The port of a tree is always in the first row.
      if (!IsTreePort(0, isOutput)) {
        (known, drawn) = (default, default);
        return false;
      }
      known = isOutput ? GetOutputPortPosition(0) : GetInputPortPosition(0);
      drawn = new Vector2(Size.X / 2, isOutput ? Size.Y : 0);
      return true;
    }

    public override void _DrawPort(int slotIndex, Vector2I position, bool left, Color color) {
      if (slotIndex == 0 && TryGetTreePort(!left, out _, out var drawn)) {
        DrawCircle(drawn, TreePortRadius * _scale, color, true, -1, true);
        return;
      }
      var icon = GetThemeIcon("port");
      DrawTexture(icon, position - icon.GetSize() / 2, color);
    }

    // ---- kinds of nodes ----

    void BuildRoot() {
      IsInTree = true;
      Title = "Root";
      BotStyle.SetTitleColor(this, BotStyle.DefaultState);
      Row(new Label { Text = "The tree starts here", HorizontalAlignment = HorizontalAlignment.Center }, output: BotSlots.Children, outputColor: BotStyle.FlowPort);
    }

    void BuildSharedTree(SharedTreeNode node) {
      IsInTree = true;
      BotStyle.SetTitleColor(this, BotStyle.Portal);
      AddOrder();
      Row(new Label { Text = "Shared tree", HorizontalAlignment = HorizontalAlignment.Center }, input: BotSlots.In, inputColor: ParentColor());
      var id = node.Id;
      var trees = new MenuButton {
        Text = node.Document.Length == 0 ? "(pick a document)" : _editor.TreeName(node.Document) ?? "(missing document)", Flat = false,
        TooltipText = "The behaviour tree that runs in this place. Double-click the node to open it.",
      };
      var ids = System.Array.Empty<string>();
      trees.AboutToPopup += () => {
        var menu = trees.GetPopup();
        menu.Clear();
        var all = _editor.FindTrees().Where(t => t.Key != Document.Id).OrderBy(t => t.Value).ToList();
        ids = all.Select(t => t.Key).ToArray();
        foreach (var (_, name) in all) {
          menu.AddItem(name);
        }
        if (all.Count == 0) {
          menu.AddItem("The project has no other behaviour tree");
          menu.SetItemDisabled(0, true);
        }
      };
      trees.GetPopup().IndexPressed += index => _editor.Edit("Set shared tree", d => ((SharedTreeNode)d.FindNode(id)).Document = ids[index]);
      Row(trees);
    }

    /// <summary>The first rows of a composite or leaf: its class, and what is in the graph inside it.</summary>
    void BuildTreeNode(BTNode asset, string typeName) {
      IsInTree = true;
      var isComposite = asset is BTComposite;
      BotStyle.SetTitleColor(this, isComposite ? BotStyle.Composite : BotStyle.Leaf);
      AddOrder();
      Row(new Label { Text = Title == typeName ? (isComposite ? "Composite" : "Leaf") : typeName, HorizontalAlignment = HorizontalAlignment.Center, Modulate = new Color(1, 1, 1, 0.6f) },
        input: BotSlots.In, inputColor: ParentColor(), output: isComposite ? BotSlots.Children : null, outputColor: BotStyle.FlowPort);
      foreach (var (slot, sign, color, what) in new[] {
        (BotSlots.Decorators, "◆", BotStyle.DecoratorPort, "Decorator"), (BotSlots.Services, "↻", BotStyle.ServicePort, "Service"),
      }) {
        foreach (var item in BotEdits.Chain(Document, _item.Id, slot)) {
          var label = new Label { Text = $"{sign} {item.Name}", TooltipText = $"{what}. Double-click the node to change it.", MouseFilter = MouseFilterEnum.Pass };
          label.AddThemeColorOverride("font_color", color);
          Row(label);
          _liveItems.Add((item.Id, label, color));
        }
      }
    }

    void BuildEntry(AssetNode node) {
      BotStyle.SetTitleColor(this, BotStyle.Entry);
      Row(new Label { Text = "Decorators", HorizontalAlignment = HorizontalAlignment.Right, TooltipText = "Checked from left to right before the node runs", MouseFilter = MouseFilterEnum.Pass },
        output: BotSlots.Decorators, outputColor: BotStyle.DecoratorPort);
      Row(new Label { Text = "Services", HorizontalAlignment = HorizontalAlignment.Right, TooltipText = "Run at their intervals while the node is active", MouseFilter = MouseFilterEnum.Pass },
        output: BotSlots.Services, outputColor: BotStyle.ServicePort);
    }

    /// <summary>A decorator or service: a link of a chain.</summary>
    void BuildChained(string typeName, Color title, Color port) {
      BotStyle.SetTitleColor(this, title);
      Row(new Label { Text = Title == typeName ? "" : typeName, HorizontalAlignment = HorizontalAlignment.Center }, input: BotSlots.In, inputColor: port,
        output: BotSlots.Next, outputColor: port);
    }

    Color ParentColor() => BotTree.ParentLink(Document, _item.Id) is { Muted: true } ? BotStyle.Muted : BotStyle.FlowPort;

    /// <summary>The number that says when the node runs.</summary>
    void AddOrder() {
      if (_editor.OrderOf(_item.Id) is not { } order) {
        return;
      }
      _order = new Label { Text = order.ToString(), TooltipText = "The order the tree is walked through: from top to bottom and from left to right", MouseFilter = MouseFilterEnum.Pass };
      _order.AddThemeColorOverride("font_color", new Color(1, 1, 1, 0.65f));
      GetTitlebarHBox().AddChild(_order);
      GetTitlebarHBox().MoveChild(_order, 0);
    }
  }
}
#endif
