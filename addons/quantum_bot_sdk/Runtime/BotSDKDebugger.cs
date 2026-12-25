namespace Quantum
{
    using Godot;

    /// <summary>
    /// Marks an entity view for the Bot SDK debugger: selecting this node shows the entity's AI. Put it next to the
    /// <see cref="QuantumEntityView"/> of the view scene of a bot. A port of the Unity component of the same name.
    /// </summary>
    /// <remarks>Main thread, inside <c>Service()</c>.</remarks>
    [GlobalClass]
    public sealed partial class BotSDKDebugger : Node, IEntityViewListener, IBotDebug
    {
        /// <summary>The entity of the view, or <see cref="EntityRef.None"/> while the view has none.</summary>
        public EntityRef BotEntityRef { get; private set; }

        void IEntityViewListener.OnActivate(QuantumEntityView view, Frame frame) => BotEntityRef = view.EntityRef;

        void IEntityViewListener.OnUpdateView(QuantumEntityView view) { }

        void IEntityViewListener.OnDeactivate(QuantumEntityView view) => BotEntityRef = EntityRef.None;

        void IEntityViewListener.OnGameChanged(QuantumEntityView view) { }
    }
}
