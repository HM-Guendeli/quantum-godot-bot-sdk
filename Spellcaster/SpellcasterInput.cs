namespace Quantum
{
    using Godot;
    using Photon.Deterministic;

    /// <summary>Sends the picked enemy to the place on the field that the player clicks.</summary>
    public partial class SpellcasterInput : Node
    {
        /// <summary>The group of the <see cref="EnemyButton"/>s.</summary>
        [Export] public ButtonGroup Enemies;

        /// <summary>Where enemies may start: in front of the castle and on the ground.</summary>
        static readonly Rect2 Field = new(-34, -7, 68, 50);

        // The game must get an input each tick, but it has none.
        public override void _Ready()
        {
            QuantumCallback.Subscribe(this, (CallbackPollInput c) => c.SetInput(new Input(), DeterministicInputFlags.Repeatable));
        }

        // The buttons take their clicks before this.
        public override void _UnhandledInput(InputEvent @event)
        {
            if (@event is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } click)
            {
                return;
            }
            var camera = GetViewport().GetCamera3D();
            var place = Godot.Plane.PlaneXZ.IntersectsRay(camera.ProjectRayOrigin(click.Position), camera.ProjectRayNormal(click.Position));
            if (place is not { } at || !Field.HasPoint(new Vector2(at.X, at.Z)) || Enemies.GetPressedButton() is not EnemyButton enemy)
            {
                return;
            }
            QuantumRunner.Default?.Game?.SendCommand(new SpawnEnemyCommand
            {
                EnemyPrototype = new AssetRef<EntityPrototype>(new AssetGuid(enemy.Prototype)),
                SpawnPosition = GodotSpace.ToQuantum(at).XZ,
            });
        }
    }
}
