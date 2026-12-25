namespace Quantum.Tests {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using Photon.Deterministic;
  using Quantum.BotSDK;
  using Quantum.Core;
  using Quantum.Testing;
  using Assert = NUnit.Framework.Assert;

  /// <summary>The Collectors game with the project's own assets: the AI that Unity compiled, the baked prototypes and map.</summary>
  public unsafe class CollectorsTests {
    const int Fps = 60;
    const int Collectibles = 16;
    static readonly AssetGuid Map = new(1710471675203725834);
    static readonly AssetGuid Systems = new(428457975628069726);
    static readonly AssetGuid Collectible = new(1346439717783882492);
    static readonly AssetGuid Player = new(1364587925268384905);
    internal static readonly AssetGuid HfsmBot = new(1494248031822376232);
    internal static readonly AssetGuid BtBot = new(1518205368992566814);
    static readonly AssetGuid Hfsm = new(455499016088207535);
    static readonly AssetGuid HfsmBlackboard = new(498242343966886961);
    static readonly AssetGuid BreakTime = new(2080849756953184934);

    internal static FrameEmulator Create(Action<RuntimeConfig> change, params AssetGuid[] bots) {
      var assets = AssetFiles.LoadAll();
      var runtimeConfig = new RuntimeConfig { Seed = 7 };
      ref var config = ref runtimeConfig.CollectorsSampleConfig;
      config.CollectiblePrototype = new AssetRef<EntityPrototype>(Collectible);
      config.PlayerCollectorPrototype = new AssetRef<EntityPrototype>(Player);
      config.ReplacementHFSM = new AssetRef<HFSMRoot>(Hfsm);
      config.ReplacementAIBlackboard = new AssetRef<AIBlackboard>(HfsmBlackboard);
      config.Bots = bots.Select(b => new AssetRef<EntityPrototype>(b)).ToArray();
      change?.Invoke(runtimeConfig);
      var systems = assets.OfType<SystemsConfig>().Single(c => c.Guid == Systems).Entries
        .Select(e => (SystemBase)Activator.CreateInstance(e.SystemType.Value)).Where(s => s is not PlayerConnectedSystem).ToArray();
      return new FrameEmulator(new FrameEmulator.Args {
        Systems = systems,
        SimulationConfig = assets.OfType<SimulationConfig>().Single(),
        RuntimeConfig = runtimeConfig,
        SessionConfig = new DeterministicSessionConfig { PlayerCount = 2, UpdateFPS = Fps },
        Map = assets.OfType<Map>().Single(m => m.Guid == Map),
        Assets = assets.Where(a => a is not SimulationConfig && a.Guid != Map).ToArray(),
      });
    }

    static EntityRef Agent<T>(Frame f) where T : unmanaged, IComponent {
      foreach (var (entity, _) in f.GetComponentIterator<T>()) {
        return entity;
      }
      return default;
    }

    /// <summary>Steps until <paramref name="done"/> or <paramref name="seconds"/> passed; returns the deliveries of <paramref name="collector"/>.</summary>
    static int Run(FrameEmulator emulator, EntityRef collector, int seconds, Func<Frame, int, bool> done) {
      var deliveries = 0;
      for (var tick = 0; tick < seconds * Fps && !done(emulator.Frame, deliveries); ++tick) {
        var loaded = emulator.Frame.Get<Collector>(collector).HasCollectible;
        emulator.Step(1);
        if (loaded && !emulator.Frame.Get<Collector>(collector).HasCollectible) {
          ++deliveries;
        }
      }
      return deliveries;
    }

    [Test]
    public void HfsmBotDeliversThreeCollectiblesThenRests() {
      using var emulator = Create(null, HfsmBot);
      emulator.Step(1);
      var bot = Agent<HFSMAgent>(emulator.Frame);
      bool Rests(Frame f) => f.Get<HFSMAgent>(bot).Data.CurrentState.Id == BreakTime;
      var deliveries = Run(emulator, bot, 60, (f, _) => Rests(f));
      Assert.That(Rests(emulator.Frame), "the bot reached its break");
      Assert.That(deliveries, Is.EqualTo(3));
      Assert.That(emulator.Frame.ComponentCount<Collectible>(), Is.EqualTo(Collectibles - 3));

      var ticks = 0;
      for (; Rests(emulator.Frame) && ticks < 10 * Fps; ++ticks) {
        emulator.Step(1);
      }
      Assert.That(ticks, Is.EqualTo(2 * Fps).Within(2), "the break lasts the two seconds of the config default");
    }

    /// <summary>
    /// Seed 0 is the level's: the bot picks up a jewel while it touches the box. With seeds 10 and 34 it touches the next jewel
    /// while it still carries one. Both left it standing still when the sample only listened to trigger enter.
    /// </summary>
    [TestCase(0)]
    [TestCase(10)]
    [TestCase(34)]
    public void HfsmBotNeverGetsStuckInATrigger(int seed) {
      using var emulator = Create(c => c.Seed = seed, HfsmBot);
      emulator.Step(1);
      var bot = Agent<HFSMAgent>(emulator.Frame);
      Run(emulator, bot, 60, (f, _) => f.ComponentCount<Collectible>() == 0 && !f.Get<Collector>(bot).HasCollectible);
      Assert.That(emulator.Frame.ComponentCount<Collectible>(), Is.Zero);
      Assert.That(!emulator.Frame.Get<Collector>(bot).HasCollectible, "the last one is delivered");
    }

    [Test]
    public void BtBotDeliversEveryCollectible() {
      using var emulator = Create(null, BtBot);
      emulator.Step(1);
      var deliveries = Run(emulator, Agent<BTAgent>(emulator.Frame), 180, (_, n) => n == Collectibles);
      Assert.That(deliveries, Is.EqualTo(Collectibles));
      Assert.That(emulator.Frame.ComponentCount<Collectible>(), Is.Zero);
    }

    [Test]
    public void BtBotFollowsACollectorThatComesClose() {
      using var emulator = Create(null, BtBot, HfsmBot);
      emulator.Step(1);
      var bot = Agent<BTAgent>(emulator.Frame);
      var other = Agent<HFSMAgent>(emulator.Frame);
      var noticed = false;
      for (var i = 0; i < 60 * Fps && !noticed; ++i) {
        emulator.Step(1);
        noticed = emulator.Frame.Get<AIBlackboardComponent>(bot).GetEntityRef(emulator.Frame, "IntruderRef") == other;
      }
      Assert.That(noticed, "the service wrote the other collector to the blackboard");
    }

    [Test]
    public void BothBotsPlayTheSameGameTwice() {
      ulong Play() {
        using var emulator = Create(null, HfsmBot, BtBot);
        emulator.Step(20 * Fps);
        Assert.That(emulator.Frame.ComponentCount<Collectible>(), Is.LessThan(Collectibles));
        return emulator.Frame.CalculateChecksum();
      }
      Assert.That(Play(), Is.EqualTo(Play()));
    }

    [Test]
    public void PlayerMovesAndABotReplacesThem() {
      using var emulator = Create(c => c.CollectorsSampleConfig.ReplaceOnDisconnect = true);
      emulator.AddPlayer(0, new RuntimePlayer());
      emulator.SetInput(0, new Input { Movement = FPVector2.Down });
      emulator.Step(Fps);
      var player = Agent<PlayerLink>(emulator.Frame);
      Assert.That(emulator.Frame.Get<Transform2D>(player).Position.Y, Is.LessThan(-FP._1));

      emulator.Frame.Signals.OnPlayerDisconnected(0);
      Assert.That(emulator.Frame.Get<HFSMAgent>(player).Data.CurrentState.Id.IsValid);
      emulator.Step(1);
    }

    [Test]
    public void BotsFillTheRoom() {
      using var emulator = Create(c => {
        c.CollectorsSampleConfig.FillRoom = true;
        c.CollectorsSampleConfig.FillRoomCooldown = 1;
      });
      emulator.Step(Fps / 2);
      Assert.That(emulator.Frame.ComponentCount<HFSMAgent>(), Is.Zero);
      emulator.Step(Fps);
      Assert.That(emulator.Frame.ComponentCount<HFSMAgent>(), Is.EqualTo(2));
      var deliveries = Run(emulator, Agent<HFSMAgent>(emulator.Frame), 30, (_, n) => n > 0);
      Assert.That(deliveries, Is.EqualTo(1));
    }
  }
}
