namespace Quantum {
  using Photon.Deterministic;

  /// <summary>
  /// The 2D template's teleport pads, map entities of the level: a character within a pad's
  /// <see cref="TeleportPad.Radius"/> is teleported to the pad's <see cref="TeleportPad.Target"/>. The pad it arrives on
  /// is kept in <see cref="PlayerCharacter.ArrivedAt"/> and does not send it back until the character has left it.
  /// </summary>
  public unsafe class TeleportSystem2D : SystemMainThread {
    public override void Update(Frame f) {
      foreach (var (entity, character) in f.Unsafe.GetComponentBlockIterator<PlayerCharacter>()) {
        var transform = f.Unsafe.GetPointer<Transform2D>(entity);
        if (character->ArrivedAt != EntityRef.None) {
          if (IsOn(f, transform->Position, character->ArrivedAt)) {
            continue;
          }
          character->ArrivedAt = EntityRef.None;
        }
        foreach (var (padEntity, pad) in f.Unsafe.GetComponentBlockIterator<TeleportPad>()) {
          if (IsOn(f, transform->Position, padEntity) && f.Unsafe.TryGetPointer<Transform2D>(pad->Target, out var target)) {
            transform->Teleport(f, target->Position);
            character->ArrivedAt = pad->Target;
            break;
          }
        }
      }
    }

    /// <summary>Whether <paramref name="position"/> is within the radius of <paramref name="pad"/>, a teleport pad with a transform.</summary>
    static bool IsOn(Frame f, FPVector2 position, EntityRef pad) {
      return f.Unsafe.TryGetPointer<TeleportPad>(pad, out var teleport)
        && f.Unsafe.TryGetPointer<Transform2D>(pad, out var transform)
        && (transform->Position - position).SqrMagnitude <= teleport->Radius * teleport->Radius;
    }
  }
}
