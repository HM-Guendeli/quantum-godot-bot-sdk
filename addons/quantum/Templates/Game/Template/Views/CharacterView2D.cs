namespace Quantum {
  using Godot;

  /// <summary>
  /// The view of a 2D character (<c>Character2D.tscn</c>): on activation it reads the entity's
  /// <see cref="PlayerCharacter"/> and shows the player's number and colour. The base class moves the target.
  /// </summary>
  public partial class CharacterView2D : QuantumEntityView {
    /// <summary>The label that shows the player's number.</summary>
    [Export] public Label Label;

    protected override void OnActivate(Frame frame) {
      var player = frame.Get<PlayerCharacter>(EntityRef).Player;
      Label.Text = PlayerColors.Name(player);
      GetNode<Node2D>(Target).Modulate = PlayerColors.Of(player);
    }
  }
}
