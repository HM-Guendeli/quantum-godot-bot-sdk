#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System.Collections.Generic;
  using Godot;

  /// <summary>
  /// Draws behaviour trees from top to bottom. <see cref="GraphEdit"/> only knows ports at the left and right side of a
  /// node, so a tree port has two places: the one Godot calculates, and the one where it is drawn and grabbed.
  /// </summary>
  public partial class BotCanvas {
    /// <summary>How far a port's position may be off: Godot rounds some of them.</summary>
    const float PortTolerance = 1.5f;

    /// <summary>The size of the area that grabs a tree port, and the part of it that is outside the node.</summary>
    static readonly Vector2 TreePortArea = new(40, 18);
    const float TreePortOutside = 11;

    readonly Curve2D _line = new();

    /// <summary>The tree nodes on the canvas.</summary>
    readonly List<BotGraphNode> _treeNodes = new();

    /// <summary>Whether the user drags a new link away from a parent. Then all of a node takes it, not just its port.</summary>
    bool _isSeekingChild;

    void SetupTree() {
      ConnectionDragStarted += (node, port, isOutput) => _isSeekingChild = isOutput && Port(node, port, true).Slot == BotSlots.Children;
      ConnectionDragEnded += () => _isSeekingChild = false;
    }

    public override Vector2[] _GetConnectionLine(Vector2 fromPosition, Vector2 toPosition) {
      var (from, isFromTree) = DrawnEnd(fromPosition, true);
      var (to, isToTree) = DrawnEnd(toPosition, false);
      Vector2 bend;
      if (isFromTree || isToTree) {
        bend = new Vector2(0, Mathf.Max(Mathf.Abs(to.Y - from.Y) * ConnectionLinesCurvature, 20 * _scale * Zoom));
      } else {
        bend = new Vector2(Mathf.Abs(to.X - from.X) * ConnectionLinesCurvature, 0);
      }
      _line.ClearPoints();
      _line.AddPoint(from, null, bend);
      _line.AddPoint(to, -bend);
      return _line.Tessellate(5, 2);
    }

    /// <summary>Where the end of a line is drawn, and whether it is at a tree port.</summary>
    (Vector2 Position, bool IsTree) DrawnEnd(Vector2 position, bool isOutput) {
      if (_treeNodes.Count > 0) {
        var zoom = Zoom;
        // Godot gives finished lines relative to the graph, but the one that is being dragged relative to the view.
        var inGraph = position / zoom;
        var inView = (position + ScrollOffset) / zoom;
        var tolerance = PortTolerance / zoom;
        foreach (var node in _treeNodes) {
          if (node.TryGetTreePort(isOutput, out var known, out var drawn)
            && (known.DistanceTo(inGraph - node.PositionOffset) < tolerance || known.DistanceTo(inView - node.PositionOffset) < tolerance)) {
            return (position + (drawn - known) * zoom, true);
          }
        }
      }
      return (position, false);
    }

    public override bool _IsInInputHotzone(GodotObject inNode, int inPort, Vector2 mousePosition) => IsAtPort((GraphNode)inNode, inPort, mousePosition, false);

    public override bool _IsInOutputHotzone(GodotObject inNode, int inPort, Vector2 mousePosition) => IsAtPort((GraphNode)inNode, inPort, mousePosition, true);

    /// <summary>Whether the mouse, at a point of the view before zooming, is where a port can be grabbed.</summary>
    bool IsAtPort(GraphNode node, int port, Vector2 mouse, bool isOutput) {
      var local = mouse - node.Position / Zoom;
      Rect2 area;
      if (node is BotGraphNode treeNode && treeNode.IsTreePort(port, isOutput) && treeNode.TryGetTreePort(isOutput, out _, out var drawn)) {
        if (!isOutput && _isSeekingChild) {
          return new Rect2(Vector2.Zero, node.Size).Grow(TreePortOutside * _scale).HasPoint(local);
        }
        var size = TreePortArea * _scale;
        area = new Rect2(drawn.X - size.X / 2, drawn.Y - (isOutput ? size.Y - TreePortOutside * _scale : TreePortOutside * _scale), size);
      } else {
        // The same as Godot's own.
        var position = isOutput ? node.GetOutputPortPosition(port) : node.GetInputPortPosition(port);
        var slot = isOutput ? node.GetOutputPortSlot(port) : node.GetInputPortSlot(port);
        var height = Mathf.Max(node.GetThemeIcon("port").GetHeight(), node.GetChild<Control>(slot).Size.Y);
        var (inner, outer) = (GetThemeConstant("port_hotzone_inner_extent"), GetThemeConstant("port_hotzone_outer_extent"));
        area = new Rect2(position.X - (isOutput ? inner : outer), position.Y - height / 2, inner + outer, height);
      }
      if (!area.HasPoint(local)) {
        return false;
      }
      foreach (var child in GetChildren()) {
        if (child is GraphNode other && other.GetRect().HasPoint(mouse * Zoom)) {
          foreach (var content in other.GetChildren()) {
            if (content is Control control && IsClickable(control, mouse - other.Position / Zoom)) {
              return false;
            }
          }
        }
      }
      return true;
    }

    /// <summary>Whether a control or one inside it takes the mouse at a point of its parent.</summary>
    static bool IsClickable(Control control, Vector2 point) {
      if (control.TopLevel || !control.Visible) {
        return false;
      }
      if (control.GetRect().HasPoint(point) && control.GetMouseFilterWithOverride() != MouseFilterEnum.Ignore) {
        return true;
      }
      foreach (var child in control.GetChildren()) {
        if (child is Control inner && IsClickable(inner, point - control.Position)) {
          return true;
        }
      }
      return false;
    }
  }
}
#endif
