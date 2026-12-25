using Photon.Deterministic;
using UnityEngine.Scripting;

namespace Quantum
{
  [Preserve]
  public unsafe class CollectibleSystem : SystemSignalsOnly, ISignalOnTrigger2D
  {
    private const int COLLECTIBLES_COUNT = 16;

    public override void OnInit(Frame frame)
    {
      for (int i = 0; i < COLLECTIBLES_COUNT; i++)
      {
        var collectibleEntity = frame.Create(frame.RuntimeConfig.CollectorsSampleConfig.CollectiblePrototype);

        var transform = frame.Unsafe.GetPointer<Transform2D>(collectibleEntity);
        var x = frame.RNG->Next(-FP._1, FP._1) * 4;
        var y = frame.RNG->Next(-FP._1, FP._1) * 4;
        transform->Position = new FPVector2(x, y);
      }
    }

    // Quantum Godot: the sample used OnTriggerEnter2D. A collector that already touched a jewel when it wanted one, or the box
    // when it picked one up, got no new enter event and stood still forever. The prototypes' CallbackFlags changed with it.
    public void OnTrigger2D(Frame frame, TriggerInfo2D info)
    {
      var collector = frame.Unsafe.GetPointer<Collector>(info.Entity);

      // If the collision was dynamic, then the character is colliding with a collectible
      if (info.IsStatic == false)
      {
        // Don't to anything if the character already has a collectible
        if (collector->HasCollectible)
          return;

        // Otherwise, destroy the collectible and update the bot data accordingly
        frame.Destroy(info.Other);

        collector->DesiredCollectible = default;
        collector->HasCollectible = true;
      }
      else
      {
        // If the collision was static, then it is the box in which collectibles are delivered
        // If the entity had a collectible, deliver it
        if (collector->HasCollectible)
        {
          collector->HasCollectible = false;
        }
      }
    }
  }
}
