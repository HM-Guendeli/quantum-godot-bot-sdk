namespace Quantum {
  using Godot;
  using Photon.Deterministic;

  /// <summary>
  /// The template's input: answers <see cref="CallbackPollInput"/> for the two local players, slot 0 with W, A, S, D and
  /// slot 1 with the arrow keys. It reads the keys directly (physical keys, so the letters sit where W, A, S, D are on
  /// every keyboard layout), so it needs no input action in the game's <c>project.godot</c>. Without a
  /// <see cref="Camera"/> the keys move along the screen (2D: Quantum's y is up); with one, along the ground relative
  /// to that camera (3D: <c>Move</c> is x and z). Main thread: Quantum polls input inside the runner's <c>Service()</c>.
  /// </summary>
  public partial class TemplateInput : Node {
    static readonly Key[][] SlotKeys = {
      new[] { Key.A, Key.D, Key.W, Key.S },
      new[] { Key.Left, Key.Right, Key.Up, Key.Down },
    };

    /// <summary>The 3D level's camera: the keys move relative to it on the ground. Empty in 2D.</summary>
    [Export] public Camera3D Camera;

    public override void _Ready() {
      QuantumCallback.Subscribe(this, (CallbackPollInput c) => c.SetInput(Poll(c.PlayerSlot), DeterministicInputFlags.Repeatable));
    }

    /// <summary>The input of the local player in <paramref name="slot"/>; nothing pressed for a slot without keys.</summary>
    Input Poll(int slot) {
      if (slot < 0 || slot >= SlotKeys.Length) {
        return default;
      }
      var keys = SlotKeys[slot];
      // Screen directions: x to the right, y down, as Godot's 2D.
      var screen = new Vector2(Axis(keys[0], keys[1]), Axis(keys[2], keys[3])).LimitLength(1);
      Vector2 move;
      if (Camera == null) {
        move = new Vector2(screen.X, -screen.Y);
      } else {
        var basis = Camera.GlobalBasis;
        var right = new Vector3(basis.X.X, 0, basis.X.Z).Normalized();
        var up = new Vector3(-basis.Z.X, 0, -basis.Z.Z).Normalized(); // the camera's forward on the ground
        var ground = right * screen.X - up * screen.Y;
        move = new Vector2(ground.X, ground.Z);
      }
      // Input is data, sent as it is to every peer, so a float conversion here keeps the simulation deterministic.
      return new Input { Move = new FPVector2(FP.FromFloat_UNSAFE(move.X), FP.FromFloat_UNSAFE(move.Y)) };
    }

    static float Axis(Key negative, Key positive) {
      return (Godot.Input.IsPhysicalKeyPressed(positive) ? 1 : 0) - (Godot.Input.IsPhysicalKeyPressed(negative) ? 1 : 0);
    }
  }
}
