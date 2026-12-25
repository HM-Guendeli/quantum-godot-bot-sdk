namespace Quantum {
  using Godot;

  /// <summary>
  /// The view of a 3D character (<c>Character3D.tscn</c>): on activation it reads the entity's
  /// <see cref="PlayerCharacter"/> and shows the player's number in the player's colour above it. The base class moves
  /// the target.
  /// </summary>
  public partial class CharacterView3D : QuantumEntityView {
    /// <summary>The label above the character.</summary>
    [Export] public Label3D Label;

    protected override void OnActivate(Frame frame) {
      var player = frame.Get<PlayerCharacter>(EntityRef).Player;
      Label.Text = PlayerColors.Name(player);
      Label.Modulate = PlayerColors.Of(player);
    }
  }
}
