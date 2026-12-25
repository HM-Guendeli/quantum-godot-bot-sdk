namespace Quantum
{
    using Godot;

    /// <summary>The view of an entity with a health bar.</summary>
    public partial class HealthView : QuantumEntityView
    {
        /// <summary>The bar, as wide as its share of the health.</summary>
        [Export] public Node3D Fill;

        protected override void OnActivate(Frame frame) => Show(frame);

        protected override void OnUpdateView() => Show(PredictedFrame);

        protected virtual void Show(Frame frame)
        {
            if (frame.TryGet<Health>(EntityRef, out var health))
            {
                Fill.Visible = health.Current > 0;
                Fill.Scale = new Vector3(Mathf.Clamp((health.Current / health.MaxValue).AsFloat, 0.001f, 1), 1, 1);
            }
        }
    }
}
