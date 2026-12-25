namespace Quantum {
  using Godot;

  /// <summary>
  /// One toggleable static of a level as its <see cref="QuantumMap"/> node follows it (DEC-148): the marker, the visual
  /// it shows and hides, its body's collider indices and the enabled state shown last. Built from the asset index's
  /// static links (<see cref="QuantumStaticLink"/>) when the map node resolves them. Main thread.
  /// </summary>
  internal sealed class StaticColliderLink {
    public StaticColliderLink(QuantumStaticCollider marker, Node visual, bool is3D, int firstIndex, int indexCount) {
      Marker = marker;
      Visual = visual;
      Is3D = is3D;
      FirstIndex = firstIndex;
      IndexCount = indexCount;
      Enabled = marker.StartsEnabled;
    }

    /// <summary>The marker, which emits <see cref="QuantumStaticCollider.EnabledChanged"/>.</summary>
    public QuantumStaticCollider Marker { get; }

    /// <summary>The <c>Node3D</c> or <c>CanvasItem</c> shown while the static is enabled; null without <see cref="QuantumStaticCollider.ToggleVisual"/>.</summary>
    public Node Visual { get; }

    /// <summary>Whether the statics are in <c>Map.StaticColliders3D</c> (a 3D body) or <c>StaticColliders2D</c>.</summary>
    public bool Is3D { get; }

    /// <summary>The collider index of the body's first static.</summary>
    public int FirstIndex { get; }

    /// <summary>How many statics the body baked into.</summary>
    public int IndexCount { get; }

    /// <summary>The enabled state shown last; the marker's start state before the first update.</summary>
    public bool Enabled { get; set; }

    /// <summary>Whether the visual was written since the link was built; the first update writes it whatever the state.</summary>
    public bool Shown { get; set; }

    /// <summary>Whether a range outside the frame's map was logged for this link.</summary>
    public bool RangeErrorLogged { get; set; }
  }
}
