namespace Quantum
{
    using Godot;

    /// <summary>The view of a collector: shows the collectible it carries.</summary>
    public partial class CollectorView : QuantumEntityView
    {
        /// <summary>Visible while the collector carries a collectible.</summary>
        [Export] public CanvasItem CarriedCollectible;

        protected override void OnActivate(Frame frame) => Show(frame);

        protected override void OnUpdateView() => Show(PredictedFrame);

        void Show(Frame frame)
        {
            CarriedCollectible.Visible = frame.TryGet<Collector>(EntityRef, out var collector) && collector.HasCollectible;
        }
    }
}
