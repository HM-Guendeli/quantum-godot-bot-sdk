namespace Quantum {
  using Photon.Deterministic;

  /// <summary>
  /// The 2D template's players: creates a character with its view and Quantum's 2D character controller for each added
  /// player and moves it by the player's <c>Move</c> input (its length clamped to 1) at
  /// <see cref="TemplateConfig.CharacterSpeed"/>. The level's static colliders stop it: the controller's raw movement
  /// query gives the correction out of them, applied as the controller's own <c>Move()</c> applies it. <c>Move()</c>
  /// itself is not used, because it steers like a side-scroller (gravity, acceleration) and this is a top-down game.
  /// </summary>
  public unsafe class PlayerSystem2D : SystemMainThread, ISignalOnPlayerAdded {
    public void OnPlayerAdded(Frame f, PlayerRef player, bool firstTime) {
      if (!firstTime) {
        return; // a player added again keeps the character it has
      }
      var config = TemplateConfig.Of(f);
      var character = f.Create();
      f.Add(character, Transform2D.Create(new FPVector2(2 * (int)player - (f.MaxPlayerCount - 1), 0)));
      f.Add(character, new PlayerCharacter { Player = player });
      f.Add(character, new View { Current = config.CharacterView });
      var controller = new CharacterController2D();
      controller.Init(f); // the SimulationConfig's DefaultCharacterController2D
      f.Add(character, controller);
    }

    public override void Update(Frame f) {
      var config = TemplateConfig.Of(f);
      foreach (var (entity, character) in f.Unsafe.GetComponentBlockIterator<PlayerCharacter>()) {
        var transform = f.Unsafe.GetPointer<Transform2D>(entity);
        var controller = f.Unsafe.GetPointer<CharacterController2D>(entity);
        // Input comes from the players' machines: each axis is clamped first, so no value can overflow the length.
        var input = f.GetPlayerInput(character->Player)->Move;
        var move = new FPVector2(FPMath.Clamp(input.X, -FP._1, FP._1), FPMath.Clamp(input.Y, -FP._1, FP._1));
        if (move.SqrMagnitude > FP._1) {
          move = move.Normalized;
        }
        var step = move * (config.CharacterSpeed * f.DeltaTime);
        var contacts = CharacterController2D.ComputeRawMovement(f, entity, transform, controller, move);
        if (contacts.Penetration > FP.EN3) {
          var controllerConfig = f.FindAsset(controller->Config);
          step += contacts.Penetration > controllerConfig.MaxPenetration ? contacts.Correction : contacts.Correction * controllerConfig.PenetrationCorrection;
        }
        transform->Position += step;
      }
    }
  }
}
