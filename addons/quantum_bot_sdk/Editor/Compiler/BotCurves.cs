#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using Photon.Deterministic;

  /// <summary>One key of a curve as an editor has it, before it is made deterministic.</summary>
  public readonly record struct BotCurveKey(float Time, float Value, float InTangent, float OutTangent);

  /// <summary>Fills <see cref="FPAnimationCurve"/>s, which the simulation reads through samples.</summary>
  public static class BotCurves {
    const int Resolution = 32;

    /// <summary>Unity's number for a curve that keeps its first and last value outside its keys.</summary>
    public const int ClampForever = 8;

    /// <summary>A curve through <paramref name="keys"/>, sorted by time, with samples like Unity's <c>AnimationCurve</c>.</summary>
    public static FPAnimationCurve Create(BotCurveKey[] keys, int preWrapMode, int postWrapMode) {
      var curve = new FPAnimationCurve {
        Keys = new FPAnimationCurve.Keyframe[keys.Length],
        PreWrapMode = preWrapMode,
        PostWrapMode = postWrapMode,
      };
      for (var i = 0; i < keys.Length; ++i) {
        curve.Keys[i].Time = FP.FromFloat_UNSAFE(keys[i].Time);
        curve.Keys[i].Value = FP.FromFloat_UNSAFE(keys[i].Value);
        curve.Keys[i].InTangent = Tangent(keys[i].InTangent);
        curve.Keys[i].OutTangent = Tangent(keys[i].OutTangent);
      }
      Bake(ref curve, keys);
      return curve;
    }

    /// <summary>Makes the samples of a curve that has only keys.</summary>
    public static void BakeIfNeeded(ref FPAnimationCurve curve) {
      if (curve.Samples is { Length: > 0 }) {
        return;
      }
      Bake(ref curve, KeysOf(curve));
    }

    /// <summary>The keys of a curve, for an editor.</summary>
    public static BotCurveKey[] KeysOf(in FPAnimationCurve curve) {
      var source = curve.Keys ?? Array.Empty<FPAnimationCurve.Keyframe>();
      var keys = new BotCurveKey[source.Length];
      for (var i = 0; i < keys.Length; ++i) {
        keys[i] = new BotCurveKey(source[i].Time.AsFloat, source[i].Value.AsFloat, Tangent(source[i].InTangent), Tangent(source[i].OutTangent));
      }
      return keys;
    }

    // A step has an infinite tangent, which the asset stores as the smallest FP.
    static FP Tangent(float value) => float.IsInfinity(value) ? FP.SmallestNonZero : FP.FromFloat_UNSAFE(value);

    static float Tangent(FP value) => value == FP.SmallestNonZero ? float.PositiveInfinity : value.AsFloat;

    static void Bake(ref FPAnimationCurve curve, BotCurveKey[] keys) {
      var start = keys.Length == 0 ? 0f : keys[0].Time;
      var end = keys.Length == 0 ? 1f : keys[^1].Time;
      curve.Resolution = Resolution;
      curve.StartTime = FP.FromFloat_UNSAFE(start);
      curve.EndTime = FP.FromFloat_UNSAFE(end);
      curve.Samples = new FP[Resolution + 1];
      var step = (end - start) / Resolution;
      for (var i = 0; i < curve.Samples.Length; ++i) {
        curve.Samples[i] = FP.FromFloat_UNSAFE(Evaluate(keys, start + step * i));
      }
    }

    /// <summary>The cubic Hermite curve through the keys, constant before the first and after the last one.</summary>
    public static float Evaluate(BotCurveKey[] keys, float time) {
      if (keys.Length == 0) {
        return 0;
      }
      if (time <= keys[0].Time) {
        return keys[0].Value;
      }
      for (var i = 1; i < keys.Length; ++i) {
        if (time >= keys[i].Time) {
          continue;
        }
        var (left, right) = (keys[i - 1], keys[i]);
        if (float.IsInfinity(left.OutTangent) || float.IsInfinity(right.InTangent)) {
          return left.Value;
        }
        var length = right.Time - left.Time;
        var t = (time - left.Time) / length;
        var (t2, t3) = (t * t, t * t * t);
        return (2 * t3 - 3 * t2 + 1) * left.Value + (t3 - 2 * t2 + t) * length * left.OutTangent
          + (3 * t2 - 2 * t3) * right.Value + (t3 - t2) * length * right.InTangent;
      }
      return keys[^1].Value;
    }
  }
}
#endif
