namespace Quantum {
  using System;
  using Photon.Deterministic;

  /// <summary>
  /// The session config values Unity derives when it loads a session config asset
  /// (<c>QuantumDeterministicSessionConfigAsset.OnAfterDeserialize</c>), so a session started from Godot uses the
  /// values Unity would. Unity's <c>OverrideHardTolerance</c> is left out. Thread-safe.
  /// </summary>
  public static class QuantumSessionConfigs {
    /// <summary>A rule-of-thumb time added for the network transport and its conditions, in milliseconds (Unity's).</summary>
    public const int AliasingSlackTimeMs = 30;

    /// <summary>
    /// The hard tolerance from the ping at which local input delay starts, as Unity computes it:
    /// <c>max(0, ceil((offsetPingStart / 2 + slack) / (1000 / updateFps)) + 2 - minInputDelay)</c>.
    /// </summary>
    /// <param name="offsetPingStart">The ping at which input delay starts (<c>InputDelayPingStart</c>), in milliseconds.</param>
    /// <param name="updateFps">The simulation rate (<c>UpdateFPS</c>).</param>
    /// <param name="minInputDelay">The minimum input delay (<c>InputDelayMin</c>), in ticks.</param>
    public static int CalculateHardToleranceFrames(int offsetPingStart, int updateFps, int minInputDelay) {
      return Math.Max(0, (int)MathF.Ceiling((offsetPingStart * 0.5f + AliasingSlackTimeMs) / (1000.0f / updateFps)) + 2 - minInputDelay);
    }

    /// <summary>
    /// A copy of <paramref name="config"/> with Unity's derived values: <c>InputDelayMin</c> at most <c>UpdateFPS</c>,
    /// <c>TimeScalePingMax</c> above <c>TimeScalePingMin</c>, <c>InputDelayMax = UpdateFPS</c> and the computed
    /// <c>InputHardTolerance</c> (<see cref="CalculateHardToleranceFrames"/>). <paramref name="config"/> is not changed.
    /// </summary>
    public static DeterministicSessionConfig WithDerivedValues(DeterministicSessionConfig config) {
      if (config == null) {
        throw new ArgumentNullException(nameof(config));
      }
      var derived = DeterministicSessionConfig.FromByteArray(DeterministicSessionConfig.ToByteArray(config));
      derived.InputDelayMin = Math.Min(derived.InputDelayMin, derived.UpdateFPS);
      derived.TimeScalePingMax = Math.Max(derived.TimeScalePingMax, derived.TimeScalePingMin + 1);
      derived.InputDelayMax = derived.UpdateFPS;
      derived.InputHardTolerance = CalculateHardToleranceFrames(derived.InputDelayPingStart, derived.UpdateFPS, derived.InputDelayMin);
      return derived;
    }
  }
}
