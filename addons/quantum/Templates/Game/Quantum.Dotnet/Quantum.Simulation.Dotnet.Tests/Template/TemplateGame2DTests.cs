namespace Quantum.Template.Tests {
  using System.Collections.Generic;
  using Photon.Deterministic;
  using Quantum.Core;
  using Quantum.Testing;
  using NUnit.Framework;
  using Assert = NUnit.Framework.Assert;

  /// <summary><see cref="FrameEmulator"/> tests of the 2D template's systems (DEC-018), on the arena of <see cref="TemplateEmulator.Arena2D"/>.</summary>
  public unsafe class TemplateGame2DTests {
    [Test]
    public void PlayerSystem_CreatesOneCharacterWithItsViewAndControllerPerAddedPlayer() {
      using var emulator = Players();

      emulator.AddPlayer(0, new RuntimePlayer());
      emulator.AddPlayer(1, new RuntimePlayer());
      emulator.Step();

      var f = emulator.Frame;
      Assert.That(f.ComponentCount<PlayerCharacter>(), Is.EqualTo(2));
      for (int player = 0; player < 2; ++player) {
        var character = CharacterOf(f, player);
        Assert.That(f.Get<View>(character).Current, Is.EqualTo(TemplateEmulator.CharacterView), $"view of player {player}");
        Assert.That(f.Get<Transform2D>(character).Position, Is.EqualTo(new FPVector2(2 * player - 1, 0)), $"start of player {player}");
        Assert.That(f.Get<CharacterController2D>(character).Config, Is.EqualTo(f.SimulationConfig.Physics.DefaultCharacterController2D), $"controller of player {player}");
      }
    }

    [Test]
    public void PlayerSystem_MovesTheCharacterBySpeedPerSecond() {
      using var emulator = Players();
      var character = AddCharacter(emulator, 0);

      emulator.SetInput(0, new Input { Move = new FPVector2(0, 1) });
      emulator.Step(30);

      var position = emulator.Frame.Get<Transform2D>(character).Position;
      Assert.That(position.X.AsFloat, Is.EqualTo(-1f), "x unchanged");
      Assert.That(position.Y.AsFloat, Is.EqualTo(2f).Within(0.01f), "half a second at speed 4");
    }

    [Test]
    public void PlayerSystem_ClampsTheMoveInputToLengthOne() {
      Assert.That(PositionAfterMove(new FPVector2(1000, 0)), Is.EqualTo(PositionAfterMove(new FPVector2(1, 0))));
    }

    [Test]
    public void PlayerSystem_ClampsAMoveInputWhoseLengthOverflows() {
      // Input comes from the players' machines: 2^16 units squares to 2^64, which wraps to a length of 0.
      Assert.That(PositionAfterMove(new FPVector2(FP.FromRaw(1L << 32), 0)), Is.EqualTo(PositionAfterMove(new FPVector2(1, 0))));
    }

    [TestCase(-1, -1, TestName = "PlayerSystem_TheBoxWallsStopTheCharacterInTheCorner")]
    [TestCase(1, 0, TestName = "PlayerSystem_ThePolygonWallStopsTheCharacter")]
    public void PlayerSystem_TheWallsStopTheCharacter(int x, int y) {
      using var emulator = Players();
      var character = AddCharacter(emulator, 0);
      var f = emulator.Frame;

      emulator.SetInput(0, new Input { Move = new FPVector2(x, y) });
      emulator.Step(5 * 60);
      var held = f.Get<Transform2D>(character).Position;
      emulator.Step(60);
      var position = f.Get<Transform2D>(character).Position;

      Assert.That((position - held).Magnitude.AsFloat, Is.LessThan(0.01f), "at rest while the input is held");
      var inner = TemplateEmulator.WallsInner;
      Assert.That(FPMath.Abs(position.X) < inner.X && FPMath.Abs(position.Y) < inner.Y, $"inside the walls: {position}");
      var reach = (inner - new FPVector2(TemplateEmulator.CharacterRadius, TemplateEmulator.CharacterRadius)).X.AsFloat;
      Assert.That(position.X.AsFloat * x, Is.EqualTo(reach).Within(0.1f), $"against the wall in x: {position}");
      if (y != 0) {
        var reachY = (inner.Y - TemplateEmulator.CharacterRadius).AsFloat;
        Assert.That(position.Y.AsFloat * y, Is.EqualTo(reachY).Within(0.1f), $"against the wall in y: {position}");
      }
    }

    [Test]
    public void TeleportPads_AreTheMapsEntitiesLinkedToEachOther() {
      using var emulator = Players();
      var pads = PadsOf(emulator.Frame);

      Assert.That(pads, Has.Count.EqualTo(2));
      var f = emulator.Frame;
      Assert.That(f.Get<TeleportPad>(pads[0]).Target, Is.EqualTo(pads[1]));
      Assert.That(f.Get<TeleportPad>(pads[1]).Target, Is.EqualTo(pads[0]));
      Assert.That(f.Get<TeleportPad>(pads[0]).Radius, Is.EqualTo(TemplateEmulator.PadRadius));
      Assert.That(f.Get<Transform2D>(pads[1]).Position, Is.EqualTo(TemplateEmulator.Pads[1]));
    }

    [Test]
    public void TeleportSystem_SendsACharacterOnAPadToTheOtherPadOnce() {
      using var emulator = Players();
      var character = AddCharacter(emulator, 0);
      var f = emulator.Frame;
      var pads = PadsOf(f);

      f.Unsafe.GetPointer<Transform2D>(character)->Position = TemplateEmulator.Pads[0] + new FPVector2(FP._0_25, 0);
      emulator.Step();
      Assert.That(f.Get<Transform2D>(character).Position, Is.EqualTo(TemplateEmulator.Pads[1]), "teleported to the other pad");
      Assert.That(f.Get<Transform2D>(character).PositionTeleportFrame, Is.EqualTo(f.Number), "as a teleport");
      Assert.That(f.Get<PlayerCharacter>(character).ArrivedAt, Is.EqualTo(pads[1]));

      emulator.Step(30);
      Assert.That(f.Get<Transform2D>(character).Position, Is.EqualTo(TemplateEmulator.Pads[1]), "not sent back while on the pad");
    }

    [Test]
    public void TeleportSystem_SendsTheCharacterBackAfterItLeftThePad() {
      using var emulator = Players();
      var character = AddCharacter(emulator, 0);
      var f = emulator.Frame;
      var pads = PadsOf(f);
      f.Unsafe.GetPointer<Transform2D>(character)->Position = TemplateEmulator.Pads[0];
      emulator.Step();

      emulator.SetInput(0, new Input { Move = new FPVector2(0, 1) });
      emulator.Step(15);
      Assert.That(f.Get<PlayerCharacter>(character).ArrivedAt, Is.EqualTo(EntityRef.None), "off the pad it arrived at");

      emulator.SetInput(0, new Input { Move = new FPVector2(0, -1) });
      emulator.Step(15);
      var position = f.Get<Transform2D>(character).Position;
      Assert.That(f.Get<PlayerCharacter>(character).ArrivedAt, Is.EqualTo(pads[0]), "back on the pad, sent to the first");
      Assert.That(position.X, Is.EqualTo(TemplateEmulator.Pads[0].X));
      Assert.That((position - TemplateEmulator.Pads[0]).Magnitude, Is.LessThan(TemplateEmulator.PadRadius), $"on the first pad: {position}");
    }

    [Test]
    public void TeleportSystem_LeavesACharacterOffThePadsAlone() {
      using var emulator = Players();
      var character = AddCharacter(emulator, 0);
      var f = emulator.Frame;

      var outside = TemplateEmulator.Pads[0] + new FPVector2(TemplateEmulator.PadRadius + FP._0_10, 0);
      f.Unsafe.GetPointer<Transform2D>(character)->Position = outside;
      emulator.Step();

      Assert.That(f.Get<Transform2D>(character).Position, Is.EqualTo(outside));
      Assert.That(f.Get<PlayerCharacter>(character).ArrivedAt, Is.EqualTo(EntityRef.None));
    }

    [Test]
    public void CoinSystem_CreatesACoinFromTheEntityPrototypeEveryIntervalInsideTheArea() {
      using var emulator = Coins(TemplateEmulator.Config());
      var f = emulator.Frame;

      emulator.Step(30);
      Assert.That(f.ComponentCount<Coin>(), Is.EqualTo(1), "the first coin at the first tick");

      emulator.Step(95);
      Assert.That(f.ComponentCount<Coin>(), Is.EqualTo(3), "one more each second");
      foreach (var (entity, coin) in f.Unsafe.GetComponentBlockIterator<Coin>()) {
        var position = f.Get<Transform2D>(entity).Position;
        Assert.That(FPMath.Abs(position.X) <= 5 && FPMath.Abs(position.Y) <= 3, $"inside the area: {position}");
        Assert.That(f.Get<View>(entity).Current, Is.EqualTo(TemplateEmulator.CoinView), "the entity prototype's self-view");
      }
    }

    [Test]
    public void CoinSystem_CreatesCoinsAtDifferentPlaces() {
      using var emulator = Coins(TemplateEmulator.Config());
      emulator.Step(125);

      var positions = new HashSet<FPVector2>();
      foreach (var (entity, coin) in emulator.Frame.Unsafe.GetComponentBlockIterator<Coin>()) {
        positions.Add(emulator.Frame.Get<Transform2D>(entity).Position);
      }
      Assert.That(positions, Has.Count.EqualTo(3));
    }

    [Test]
    public void CoinSystem_DestroysACoinAfterTheEntityPrototypesLifetime() {
      using var emulator = Coins(TemplateEmulator.Config(config => config.CoinInterval = 10), lifetime: 1);
      var f = emulator.Frame;

      emulator.Step(60);
      Assert.That(f.ComponentCount<Coin>(), Is.EqualTo(1), "alive for its lifetime");

      emulator.Step(5);
      Assert.That(f.ComponentCount<Coin>(), Is.Zero, "destroyed after its lifetime");
    }

    [Test]
    public void CoinSystem_DestroysACoinACharacterReaches() {
      using var emulator = Coins(TemplateEmulator.Config());
      var f = emulator.Frame;
      emulator.Step();
      var coin = OnlyCoin(f);

      var character = f.Create();
      f.Add(character, Transform2D.Create(f.Get<Transform2D>(coin).Position + new FPVector2(FP._0_25, 0)));
      f.Add(character, new PlayerCharacter { Player = 0 });
      emulator.Step();

      Assert.That(f.Exists(coin), Is.False, "collected");
    }

    [Test]
    public void CoinSystem_KeepsACoinNoCharacterReaches() {
      using var emulator = Coins(TemplateEmulator.Config());
      var f = emulator.Frame;
      emulator.Step();
      var coin = OnlyCoin(f);

      var character = f.Create();
      f.Add(character, Transform2D.Create(f.Get<Transform2D>(coin).Position + new FPVector2(FP._0_75, 0)));
      f.Add(character, new PlayerCharacter { Player = 0 });
      emulator.Step();

      Assert.That(f.Exists(coin), "out of the pickup radius");
    }

    /// <summary>The 2D level's systems but the coins, on the 2D arena.</summary>
    static FrameEmulator Players() {
      return TemplateEmulator.Create(TemplateEmulator.Config(), TemplateEmulator.Arena2D(), null,
        new PhysicsSystem2D(), new EntityPrototypeSystem(), new PlayerSystem2D(), new TeleportSystem2D());
    }

    /// <summary>The coin system alone, with a coin entity prototype of <paramref name="lifetime"/> seconds.</summary>
    static FrameEmulator Coins(TemplateConfig config, int lifetime = 5) {
      return TemplateEmulator.Create(config, null, TemplateEmulator.CoinPrototype2D(lifetime), new CoinSystem2D());
    }

    static FPVector2 PositionAfterMove(FPVector2 move) {
      using var emulator = Players();
      var character = AddCharacter(emulator, 0);
      emulator.SetInput(0, new Input { Move = move });
      emulator.Step(30);
      return emulator.Frame.Get<Transform2D>(character).Position;
    }

    static EntityRef AddCharacter(FrameEmulator emulator, PlayerRef player) {
      emulator.AddPlayer(player, new RuntimePlayer());
      emulator.Step();
      return CharacterOf(emulator.Frame, player);
    }

    static EntityRef CharacterOf(Frame f, PlayerRef player) {
      foreach (var (entity, character) in f.Unsafe.GetComponentBlockIterator<PlayerCharacter>()) {
        if (character->Player == player) {
          return entity;
        }
      }
      Assert.Fail($"no character of player {player}");
      return default;
    }

    /// <summary>The teleport pads by their map entity index.</summary>
    static List<EntityRef> PadsOf(Frame f) {
      var pads = new SortedList<int, EntityRef>();
      foreach (var (entity, pad) in f.Unsafe.GetComponentBlockIterator<TeleportPad>()) {
        pads.Add(f.Get<MapEntityLink>(entity).Index, entity);
      }
      return new List<EntityRef>(pads.Values);
    }

    static EntityRef OnlyCoin(Frame f) {
      Assert.That(f.ComponentCount<Coin>(), Is.EqualTo(1));
      foreach (var (entity, coin) in f.Unsafe.GetComponentBlockIterator<Coin>()) {
        return entity;
      }
      return default;
    }
  }
}
