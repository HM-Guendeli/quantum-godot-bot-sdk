namespace Quantum.Template.Tests {
  using System.Collections.Generic;
  using System.Linq;
  using Photon.Deterministic;
  using Quantum.Prototypes;
  using Quantum.Testing;

  /// <summary>
  /// Creates the template's config, the maps and the coin entity prototype of the tests (built in code, as the baker builds
  /// them from the levels and entity prototype scenes) and <see cref="FrameEmulator"/>s that run the template's systems with them.
  /// </summary>
  public static class TemplateEmulator {
    /// <summary>Players of every emulator.</summary>
    public const int Players = 2;

    /// <summary>Ticks per second of every emulator, as the template's levels run.</summary>
    public const int UpdateFPS = 60;

    /// <summary>Half the inner size of the tests' arena: its walls start at x = ±5.5 and y (3D: z) = ±3.5.</summary>
    public static readonly FPVector2 WallsInner = new FPVector2(FP._5 + FP._0_50, FP._3 + FP._0_50);

    /// <summary>The radius of the tests' character controllers (2D and 3D).</summary>
    public static readonly FP CharacterRadius = FP._0_25;

    /// <summary>The places of the two teleport pads, map entities 0 and 1 (3D: x and z on the ground).</summary>
    public static readonly FPVector2[] Pads = { new FPVector2(-4, -2), new FPVector2(4, -2) };

    /// <summary>The radius of the tests' teleport pads.</summary>
    public static readonly FP PadRadius = FP._0_50;

    /// <summary>The lifetime of a coin of the tests' coin entity prototype, in seconds.</summary>
    public static readonly FP CoinLifetime = 5;

    /// <summary>The view the tests' characters get.</summary>
    public static readonly AssetRef<EntityView> CharacterView = new AssetGuid(1001);

    /// <summary>The self-view of the tests' coin entity prototype.</summary>
    public static readonly AssetRef<EntityView> CoinView = new AssetGuid(1002);

    /// <summary>The tests' coin entity prototype (<see cref="CoinPrototype2D"/> or <see cref="CoinPrototype3D"/>).</summary>
    public static readonly AssetRef<EntityPrototype> CoinPrototype = new AssetGuid(1003);

    static readonly AssetGuid CharacterController2D = new AssetGuid(1004);
    static readonly AssetGuid CharacterController3D = new AssetGuid(1005);

    /// <summary>
    /// A config with the tests' values: speed 4, coin area extents (5, 3), a coin every second from
    /// <see cref="CoinPrototype"/>, pickup radius 0.5. <paramref name="change"/> changes it before it is used.
    /// </summary>
    public static TemplateConfig Config(System.Action<TemplateConfig> change = null) {
      return AssetObject.Create<TemplateConfig>(config => {
        config.Guid = new AssetGuid(1000);
        config.CharacterView = CharacterView;
        config.CoinPrototype = CoinPrototype;
        config.CharacterSpeed = 4;
        config.ArenaExtents = new FPVector2(5, 3);
        config.CoinInterval = 1;
        config.PickupRadius = FP._0_50;
        change?.Invoke(config);
      });
    }

    /// <summary>The 2D coin entity prototype: a <c>Coin</c> with <paramref name="lifetime"/> and the self-view <see cref="CoinView"/>.</summary>
    public static EntityPrototype CoinPrototype2D(FP lifetime) {
      return CoinEntityPrototype(new Transform2DPrototype(), new CoinPrototype { TimeLeft = lifetime });
    }

    /// <summary>The 3D coin entity prototype: a <c>Coin</c> with <paramref name="lifetime"/> and the self-view <see cref="CoinView"/>.</summary>
    public static EntityPrototype CoinPrototype3D(FP lifetime) {
      return CoinEntityPrototype(new Transform3DPrototype(), new CoinPrototype { TimeLeft = lifetime });
    }

    /// <summary>
    /// The 2D arena: box walls on the left, top and bottom and a polygon wall on the right, 0.5 thick, around
    /// <see cref="WallsInner"/>, and the two linked teleport pads at <see cref="Pads"/> as map entities.
    /// </summary>
    public static Map Arena2D() {
      var inner = WallsInner;
      var thickness = FP._0_50;
      var halfLength = inner.X + thickness;
      var right = new FPVector2[] { new FPVector2(-FP._0_25, -halfLength), new FPVector2(FP._0_25, -halfLength), new FPVector2(FP._0_25, halfLength), new FPVector2(-FP._0_25, halfLength) };
      var statics = new[] {
        Box2D(new FPVector2(0, inner.Y + FP._0_25), new FPVector2(halfLength, FP._0_25)),
        Box2D(new FPVector2(0, -inner.Y - FP._0_25), new FPVector2(halfLength, FP._0_25)),
        Box2D(new FPVector2(-inner.X - FP._0_25, 0), new FPVector2(FP._0_25, halfLength)),
        new MapStaticCollider2D {
          Position = new FPVector2(inner.X + FP._0_25, 0),
          ShapeType = Shape2DType.Polygon,
          PolygonCollider = new MapStaticCollider2DPolygonData { Vertices = right, Normals = FPVector2.CalculatePolygonNormals(right) },
        },
      };
      return CreateMap(map => {
        for (var i = 0; i < statics.Length; ++i) {
          statics[i].StaticData = new StaticColliderData { ColliderIndex = i };
        }
        map.StaticColliders2D = statics;
        map.MapEntities = Pads.Select((pad, i) => ComponentPrototypeSet.FromArray(new ComponentPrototype[] {
          new Transform2DPrototype { Position = pad },
          new TeleportPadPrototype { Target = MapEntityId.Create(1 - i), Radius = PadRadius },
        })).ToArray();
      });
    }

    /// <summary>
    /// The 3D arena: four box walls, 0.5 thick and 1 high, on the ground around <see cref="WallsInner"/> (x and z), and
    /// the two linked teleport pads at <see cref="Pads"/> as map entities.
    /// </summary>
    public static Map Arena3D() {
      var inner = WallsInner;
      var halfLength = inner.X + FP._0_50;
      var statics = new[] {
        Box3D(new FPVector3(0, FP._0_50, inner.Y + FP._0_25), new FPVector3(halfLength, FP._0_50, FP._0_25)),
        Box3D(new FPVector3(0, FP._0_50, -inner.Y - FP._0_25), new FPVector3(halfLength, FP._0_50, FP._0_25)),
        Box3D(new FPVector3(-inner.X - FP._0_25, FP._0_50, 0), new FPVector3(FP._0_25, FP._0_50, halfLength)),
        Box3D(new FPVector3(inner.X + FP._0_25, FP._0_50, 0), new FPVector3(FP._0_25, FP._0_50, halfLength)),
      };
      return CreateMap(map => {
        for (var i = 0; i < statics.Length; ++i) {
          statics[i].StaticData = new StaticColliderData { ColliderIndex = i };
        }
        map.StaticColliders3D = statics;
        map.MapEntities = Pads.Select((pad, i) => ComponentPrototypeSet.FromArray(new ComponentPrototype[] {
          new Transform3DPrototype { Position = new FPVector3(pad.X, 0, pad.Y) },
          new TeleportPadPrototype { Target = MapEntityId.Create(1 - i), Radius = PadRadius },
        })).ToArray();
      });
    }

    /// <summary>
    /// An emulator for <see cref="Players"/> players that runs <paramref name="systems"/> with <paramref name="config"/>,
    /// <paramref name="map"/> (or none) and <paramref name="coinPrototype"/> (or none) as <see cref="CoinPrototype"/>. Its
    /// <c>SimulationConfig</c> names the tests' character controller configs, as the template's does.
    /// </summary>
    public static FrameEmulator Create(TemplateConfig config, Map map, EntityPrototype coinPrototype, params SystemBase[] systems) {
      var simulationConfig = FrameEmulator.CreateSimulationConfig();
      simulationConfig.Physics.DefaultCharacterController2D = new AssetRef<CharacterController2DConfig>(CharacterController2D);
      simulationConfig.Physics.DefaultCharacterController3D = new AssetRef<CharacterController3DConfig>(CharacterController3D);
      var assets = new List<AssetObject> {
        config,
        AssetObject.Create<CharacterController2DConfig>(c => {
          c.Guid = CharacterController2D;
          c.Radius = CharacterRadius;
        }),
        AssetObject.Create<CharacterController3DConfig>(c => {
          c.Guid = CharacterController3D;
          c.Radius = CharacterRadius;
        }),
      };
      if (coinPrototype != null) {
        coinPrototype.Guid = CoinPrototype.Id;
        assets.Add(coinPrototype);
      }
      return new FrameEmulator(new FrameEmulator.Args {
        Systems = systems,
        SimulationConfig = simulationConfig,
        RuntimeConfig = new RuntimeConfig { TemplateConfig = config },
        SessionConfig = new DeterministicSessionConfig { PlayerCount = Players, UpdateFPS = UpdateFPS },
        Map = map,
        Assets = assets.ToArray(),
      });
    }

    static MapStaticCollider2D Box2D(FPVector2 position, FPVector2 extents) {
      return new MapStaticCollider2D { Position = position, ShapeType = Shape2DType.Box, BoxExtents = extents };
    }

    static MapStaticCollider3D Box3D(FPVector3 position, FPVector3 extents) {
      return new MapStaticCollider3D { Position = position, Rotation = FPQuaternion.Identity, ShapeType = Shape3DType.Box, BoxExtents = extents };
    }

    static Map CreateMap(System.Action<Map> fill) {
      return AssetObject.Create<Map>(map => {
        map.Guid = new AssetGuid(1010);
        fill(map);
      });
    }

    static EntityPrototype CoinEntityPrototype(ComponentPrototype transform, CoinPrototype coin) {
      return AssetObject.Create<EntityPrototype>(prototype => {
        prototype.Container = ComponentPrototypeSet.FromArray(new ComponentPrototype[] { transform, coin, new ViewPrototype { Current = CoinView } });
      });
    }
  }
}
