namespace Quantum
{
    using Godot;

    /// <summary>The view of the castle: shows its health, and that the game is lost.</summary>
    public partial class CastleView : HealthView
    {
        /// <summary>Visible once the castle has no health left.</summary>
        [Export] public CanvasItem Lost;

        protected override void Show(Frame frame)
        {
            base.Show(frame);
            Lost.Visible = frame.TryGet<Health>(EntityRef, out var health) && health.Current <= 0;
        }
    }
}
