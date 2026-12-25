namespace Quantum
{
    using Godot;

    /// <summary>The view of an enemy: shows its health and the spell that slows it.</summary>
    public partial class EnemyView : HealthView
    {
        /// <summary>Visible while an ice spell stops the enemy.</summary>
        [Export] public Node3D Frozen;

        /// <summary>Visible while a swamp slows the enemy.</summary>
        [Export] public Node3D Slowed;

        protected override void Show(Frame frame)
        {
            base.Show(frame);
            var hasSpell = frame.TryGet<SpeedModifier>(EntityRef, out var modifier);
            Frozen.Visible = hasSpell && modifier.Multiplier == 0;
            Slowed.Visible = hasSpell && modifier.Multiplier > 0;
        }
    }
}
