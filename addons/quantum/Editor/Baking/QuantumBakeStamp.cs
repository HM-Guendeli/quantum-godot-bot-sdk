#if TOOLS
namespace Quantum.Editor {
  using System;

  /// <summary>
  /// One recorded scene's entry in <see cref="QuantumBakeTimes"/>: its bake time (<see cref="QuantumSceneBake.BakeTime"/>)
  /// and, for a scene with outputs (a level or an entity prototype scene), the MVID of the gameplay assembly its outputs were baked with
  /// (<see cref="QuantumBakeTimes.GameplayMvid"/>); null for a view scene, which bakes no gameplay types.
  /// </summary>
  internal readonly record struct QuantumBakeStamp(long Time, Guid? GameplayMvid);
}
#endif
