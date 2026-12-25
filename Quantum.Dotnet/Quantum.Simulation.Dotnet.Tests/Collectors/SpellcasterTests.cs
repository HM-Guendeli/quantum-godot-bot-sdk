namespace Quantum.Tests {
  using System;
  using System.Linq;
  using Photon.Deterministic;
  using Quantum.Core;
  using Quantum.Testing;
  using Assert = NUnit.Framework.Assert;

  /// <summary>The Spellcaster level with the project's own assets: its compiled utility theory document, prototypes and map.</summary>
  public unsafe class SpellcasterTests {
    const int Fps = 60;
    static readonly AssetGuid Map = new(3117678447127958250);
    static readonly AssetGuid Systems = new(324497029216924083);
    static readonly AssetGuid Blackboard = new(471601307543728899);
    internal static readonly AssetGuid Soldier = new(1314402207531572211);
    static readonly AssetGuid Necromancer = new(1324793428398406608);
    static readonly AssetGuid Knight = new(1410192386537224771);

    internal static FrameEmulator Create(params Type[] without) {
      var assets = AssetFiles.LoadAll();
      var runtimeConfig = new RuntimeConfig { Seed = 7 };
      runtimeConfig.SpellcasterSampleConfig.UTBlackboard = new AssetRef<AIBlackboard>(Blackboard);
      var emulator = new FrameEmulator(new FrameEmulator.Args {
        Systems = assets.OfType<SystemsConfig>().Single(c => c.Guid == Systems).Entries.Where(e => !without.Contains(e.SystemType.Value))
          .Select(e => (SystemBase)Activator.CreateInstance(e.SystemType.Value)).ToArray(),
        SimulationConfig = assets.OfType<SimulationConfig>().Single(),
        RuntimeConfig = runtimeConfig,
        SessionConfig = new DeterministicSessionConfig { PlayerCount = 1, UpdateFPS = Fps },
        Map = assets.OfType<Map>().Single(m => m.Guid == Map),
        Assets = assets.Where(a => a is not SimulationConfig && a.Guid != Map).ToArray(),
      });
      emulator.Step(1);
      return emulator;
    }

    internal static EntityRef Send(FrameEmulator emulator, AssetGuid enemy, FP x, FP z) {
      var entity = emulator.Frame.Create(new AssetRef<EntityPrototype>(enemy));
      emulator.Frame.Unsafe.GetPointer<Transform3D>(entity)->Position = new FPVector3(x, 0, z);
      return entity;
    }

    static FP CastleHealth(Frame f) => f.Get<Health>(f.GetSingletonEntityRef<Castle>()).Current;

    /// <summary>Steps until <paramref name="done"/> or <paramref name="seconds"/> passed; returns the kinds of spells that were cast.</summary>
    static ESpell[] Run(FrameEmulator emulator, int seconds, Func<Frame, bool> done) {
      var cast = new System.Collections.Generic.HashSet<ESpell>();
      for (var tick = 0; tick < seconds * Fps && !done(emulator.Frame); ++tick) {
        emulator.Step(1);
        foreach (var (_, spell) in emulator.Frame.GetComponentIterator<Spell>()) {
          cast.Add(spell.SpellType);
        }
      }
      return cast.OrderBy(s => s).ToArray();
    }

    [Test]
    public void ALoneSoldierDiesBeforeItReachesTheCastle() {
      using var emulator = Create();
      var soldier = Send(emulator, Soldier, 0, 15);
      var cast = Run(emulator, 20, f => !f.Exists(soldier));
      Assert.That(!emulator.Frame.Exists(soldier));
      Assert.That(cast, Is.Not.Empty);
      Assert.That(CastleHealth(emulator.Frame).AsInt, Is.EqualTo(20));
    }

    [Test]
    public void WithoutTheSpellcasterEnemiesHurtTheCastle() {
      using var emulator = Create(typeof(SpellcasterSystem));
      var soldier = Send(emulator, Soldier, 0, 0);
      Run(emulator, 20, f => !f.Exists(soldier));
      Assert.That(!emulator.Frame.Exists(soldier), "it dies at the castle");
      Assert.That(CastleHealth(emulator.Frame).AsInt, Is.EqualTo(19));
    }

    [Test]
    public void ADamagedCastleIsHealed() {
      using var emulator = Create();
      var castle = emulator.Frame.GetSingletonEntityRef<Castle>();
      emulator.Frame.Unsafe.GetPointer<Health>(castle)->Current = 5;
      var cast = Run(emulator, 60, f => CastleHealth(f) > 10);
      Assert.That(cast, Does.Contain(ESpell.Holy));
      Assert.That(CastleHealth(emulator.Frame).AsInt, Is.GreaterThan(10));
    }

    [Test]
    public void TheSpellcasterFindsAUseForEachSpell() {
      using var emulator = Create();
      // Lightning is for a lone enemy, the holy spell for a damaged castle, the others for groups.
      var alone = Send(emulator, Knight, 0, 10);
      emulator.Frame.Unsafe.GetPointer<Health>(emulator.Frame.GetSingletonEntityRef<Castle>())->Current = 10;
      var first = Run(emulator, 40, f => !f.Exists(alone) && CastleHealth(f) > 18);
      for (var x = -2; x <= 2; ++x) {
        Send(emulator, Soldier, x * 2, 10);
      }
      Send(emulator, Knight, 0, 4);
      Send(emulator, Necromancer, 0, 14);
      var cast = first.Union(Run(emulator, 40, _ => false)).OrderBy(s => s).ToArray();
      Assert.That(cast, Is.EqualTo(Enum.GetValues<ESpell>().OrderBy(s => s).ToArray()));
    }

    [Test]
    public void TheGameStopsWhenTheCastleFalls() {
      using var emulator = Create();
      for (var i = 0; i < 24; ++i) {
        Send(emulator, Knight, -24 + 2 * i, -5);
      }
      Run(emulator, 30, f => CastleHealth(f) <= 0);
      Assert.That(CastleHealth(emulator.Frame).AsInt, Is.LessThanOrEqualTo(0));
      var walker = Send(emulator, Soldier, 0, 15);
      emulator.Step(Fps);
      Assert.That(emulator.Frame.Get<Transform3D>(walker).Position.Z.AsInt, Is.EqualTo(15));
    }
  }
}
