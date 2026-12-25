namespace Quantum {
  using Photon.Deterministic;

  /// <summary>
  /// The 3D template's coins: destroys each coin whose time is up or that a character reached, then creates a coin from
  /// the coin entity prototype (<see cref="TemplateConfig.CoinPrototype"/>: the <see cref="Coin"/> with its lifetime and the view)
  /// at a random place on the ground of the coin area every <see cref="TemplateConfig.CoinInterval"/> seconds, the first
  /// one in the first tick.
  /// </summary>
  public unsafe class CoinSystem3D : SystemMainThread {
    public override void Update(Frame f) {
      var config = TemplateConfig.Of(f);
      var pickupDistance = config.PickupRadius * config.PickupRadius;
      foreach (var (entity, coin) in f.Unsafe.GetComponentBlockIterator<Coin>()) {
        coin->TimeLeft -= f.DeltaTime;
        if (coin->TimeLeft <= 0 || IsReached(f, f.Get<Transform3D>(entity).Position, pickupDistance)) {
          f.Destroy(entity);
        }
      }

      f.Global->CoinTimer -= f.DeltaTime;
      if (f.Global->CoinTimer > 0) {
        return;
      }
      f.Global->CoinTimer += config.CoinInterval;
      var extents = config.ArenaExtents;
      var position = new FPVector3(f.RNG->NextInclusive(-extents.X, extents.X), 0, f.RNG->NextInclusive(-extents.Y, extents.Y));
      var created = f.Create(config.CoinPrototype);
      f.Unsafe.GetPointer<Transform3D>(created)->Position = position;
    }

    static bool IsReached(Frame f, FPVector3 position, FP pickupDistance) {
      foreach (var (entity, character) in f.Unsafe.GetComponentBlockIterator<PlayerCharacter>()) {
        if ((f.Get<Transform3D>(entity).Position - position).SqrMagnitude <= pickupDistance) {
          return true;
        }
      }
      return false;
    }
  }
}
