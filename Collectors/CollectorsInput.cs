namespace Quantum
{
    using Godot;
    using Photon.Deterministic;

    /// <summary>Moves the local player's collector with W, A, S, D or the arrow keys.</summary>
    public partial class CollectorsInput : Node
    {
        public override void _Ready()
        {
            QuantumCallback.Subscribe(this, (CallbackPollInput c) => c.SetInput(Poll(), DeterministicInputFlags.Repeatable));
        }

        static Input Poll()
        {
            // Quantum's y points up on the screen.
            var x = Axis(Key.A, Key.D, Key.Left, Key.Right);
            var y = Axis(Key.S, Key.W, Key.Down, Key.Up);
            return new Input { Movement = new FPVector2(x, y).Normalized };
        }

        static int Axis(Key negative, Key positive, Key negativeArrow, Key positiveArrow)
        {
            return Pressed(positive, positiveArrow) - Pressed(negative, negativeArrow);
        }

        static int Pressed(Key key, Key arrow)
        {
            return Godot.Input.IsPhysicalKeyPressed(key) || Godot.Input.IsPhysicalKeyPressed(arrow) ? 1 : 0;
        }
    }
}
