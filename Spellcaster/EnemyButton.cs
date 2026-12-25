namespace Quantum
{
    using Godot;

    /// <summary>Picks the enemy that a click on the field sends.</summary>
    public partial class EnemyButton : Godot.Button
    {
        /// <summary>The entity prototype of the enemy.</summary>
        [Export(PropertyHint.None, AssetPropertyCodec.GuidHint)] public long Prototype;
    }
}
