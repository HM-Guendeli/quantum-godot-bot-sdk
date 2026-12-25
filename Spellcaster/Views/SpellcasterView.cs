namespace Quantum
{
    using Godot;

    /// <summary>The view of the spellcaster, who jumps with each spell.</summary>
    public partial class SpellcasterView : QuantumEntityView
    {
        [Export] public Node3D Body;

        Tween _jump;

        protected override void OnActivate(Frame frame) => SubscribeEvent((EventOnSpellUsed _) => Jump());

        void Jump()
        {
            _jump?.Kill();
            _jump = CreateTween();
            _jump.TweenProperty(Body, "position:y", 0.8f, 0.08f);
            _jump.TweenProperty(Body, "position:y", 0f, 0.15f);
        }
    }
}
