namespace Quantum {
  using System;
  using Godot;
  using Photon.Deterministic;

  /// <summary>
  /// The one conversion between Godot and Quantum coordinates (DEC-055), shared by the baker, the views and the
  /// prediction areas. 3D maps one to one: positions and quaternions copy component by component (the same Hamilton
  /// convention), and Quantum's forward <c>(0, 0, 1)</c> is Godot's <see cref="Vector3.ModelFront"/>. 2D maps Godot's
  /// pixels with y down to Quantum units with y up: positions are <c>(x, −y) / PixelsPerUnit</c>, lengths are divided by
  /// <see cref="PixelsPerUnit"/>, and angles are negated (R006 F2).
  /// <para>
  /// Godot values become <see cref="FP"/> with <see cref="FP.FromFloat_UNSAFE"/>, as Unity's baker converts: that is
  /// for edit time (baking, authoring) and for the prediction areas, which never reach a verified frame, never inside
  /// the simulation, whose inputs must not depend on float math.
  /// Pure functions; <see cref="PixelsPerUnit"/> is read once from the project setting. Any thread.
  /// </para>
  /// </summary>
  public static class GodotSpace {
    /// <summary>The project setting of <see cref="PixelsPerUnit"/>, registered by the Quantum editor plugin.</summary>
    public const string PixelsPerUnitSetting = "quantum/2d/pixels_per_unit";

    /// <summary>The default of <see cref="PixelsPerUnitSetting"/>.</summary>
    public const float DefaultPixelsPerUnit = 100;

    /// <summary>The smallest value of <see cref="PixelsPerUnitSetting"/>.</summary>
    public const float MinPixelsPerUnit = 0.01f;

    /// <summary>The largest value of <see cref="PixelsPerUnitSetting"/>, far inside the range of <see cref="FP"/>.</summary>
    public const float MaxPixelsPerUnit = 10000;

    /// <summary>
    /// Godot pixels per Quantum unit in 2D: the project setting <see cref="PixelsPerUnitSetting"/>, read on first use.
    /// A value outside <see cref="MinPixelsPerUnit"/> to <see cref="MaxPixelsPerUnit"/> is logged and the default used.
    /// </summary>
    public static FP PixelsPerUnit { get; } = FP.FromFloat_UNSAFE(ReadPixelsPerUnit());

    // Declared after PixelsPerUnit: static initializers run in declaration order.
    static readonly float PixelsPerUnitFloat = PixelsPerUnit.AsFloat;

    /// <summary>A Godot 3D position or direction as a Quantum vector (edit time).</summary>
    public static FPVector3 ToQuantum(Vector3 v) {
      return new FPVector3(FP.FromFloat_UNSAFE(v.X), FP.FromFloat_UNSAFE(v.Y), FP.FromFloat_UNSAFE(v.Z));
    }

    /// <summary>A Quantum 3D vector as a Godot vector.</summary>
    public static Vector3 ToGodot(FPVector3 v) {
      return new Vector3(v.X.AsFloat, v.Y.AsFloat, v.Z.AsFloat);
    }

    /// <summary>A Godot rotation as a Quantum quaternion, component by component (edit time).</summary>
    public static FPQuaternion ToQuantum(Quaternion q) {
      return new FPQuaternion(FP.FromFloat_UNSAFE(q.X), FP.FromFloat_UNSAFE(q.Y), FP.FromFloat_UNSAFE(q.Z), FP.FromFloat_UNSAFE(q.W));
    }

    /// <summary>
    /// A Quantum quaternion as a Godot quaternion, component by component; not normalized, so fixed-point rounding
    /// remains (normalize it before Godot calls that require a unit quaternion).
    /// </summary>
    public static Quaternion ToGodot(FPQuaternion q) {
      return new Quaternion(q.X.AsFloat, q.Y.AsFloat, q.Z.AsFloat, q.W.AsFloat);
    }

    /// <summary>
    /// A Godot 3D transform as a Quantum matrix (edit time): the basis columns and the origin, with scale, the layout
    /// <c>MeshTriangleVerticesCcw.Create</c> takes to bring mesh vertices into world space.
    /// </summary>
    public static FPMatrix4x4 ToQuantum(Godot.Transform3D t) {
      var m = FPMatrix4x4.Identity;
      m.M00 = FP.FromFloat_UNSAFE(t.Basis.Column0.X);
      m.M10 = FP.FromFloat_UNSAFE(t.Basis.Column0.Y);
      m.M20 = FP.FromFloat_UNSAFE(t.Basis.Column0.Z);
      m.M01 = FP.FromFloat_UNSAFE(t.Basis.Column1.X);
      m.M11 = FP.FromFloat_UNSAFE(t.Basis.Column1.Y);
      m.M21 = FP.FromFloat_UNSAFE(t.Basis.Column1.Z);
      m.M02 = FP.FromFloat_UNSAFE(t.Basis.Column2.X);
      m.M12 = FP.FromFloat_UNSAFE(t.Basis.Column2.Y);
      m.M22 = FP.FromFloat_UNSAFE(t.Basis.Column2.Z);
      m.M03 = FP.FromFloat_UNSAFE(t.Origin.X);
      m.M13 = FP.FromFloat_UNSAFE(t.Origin.Y);
      m.M23 = FP.FromFloat_UNSAFE(t.Origin.Z);
      return m;
    }

    /// <summary>A Godot 2D position in pixels (y down) as a Quantum position in units (y up) (edit time).</summary>
    public static FPVector2 ToQuantum2D(Vector2 v) {
      return ToQuantum2D(v, PixelsPerUnit);
    }

    /// <summary>
    /// <see cref="ToQuantum2D(Vector2)"/> with the given pixels per unit instead of <see cref="PixelsPerUnit"/>: the
    /// baker converts with the value it records, read from the setting at bake time (DEC-099).
    /// </summary>
    public static FPVector2 ToQuantum2D(Vector2 v, FP pixelsPerUnit) {
      return new FPVector2(FP.FromFloat_UNSAFE(v.X) / pixelsPerUnit, -FP.FromFloat_UNSAFE(v.Y) / pixelsPerUnit);
    }

    /// <summary>
    /// A Godot 2D direction (y down) as a Quantum direction (y up), not scaled by <see cref="PixelsPerUnit"/>, so a unit
    /// vector stays one (float math: not for simulation input).
    /// </summary>
    public static FPVector2 ToQuantumDirection2D(Vector2 v) {
      return new FPVector2(FP.FromFloat_UNSAFE(v.X), -FP.FromFloat_UNSAFE(v.Y));
    }

    /// <summary>A Quantum 2D position in units (y up) as a Godot position in pixels (y down).</summary>
    public static Vector2 ToGodot2D(FPVector2 v) {
      return new Vector2(v.X.AsFloat * PixelsPerUnitFloat, -v.Y.AsFloat * PixelsPerUnitFloat);
    }

    /// <summary>A Godot 2D angle (radians, clockwise on screen) as a Quantum angle (counter-clockwise) (edit time).</summary>
    public static FP ToQuantumAngle2D(float radians) {
      return -FP.FromFloat_UNSAFE(radians);
    }

    /// <summary>A Quantum 2D angle (radians, counter-clockwise) as a Godot angle (clockwise on screen).</summary>
    public static float ToGodotAngle2D(FP radians) {
      return -radians.AsFloat;
    }

    /// <summary>A Godot 2D length in pixels, such as a radius or an extent, in Quantum units (edit time).</summary>
    public static FP ToQuantumLength2D(float pixels) {
      return ToQuantumLength2D(pixels, PixelsPerUnit);
    }

    /// <summary><see cref="ToQuantumLength2D(float)"/> with the given pixels per unit instead of <see cref="PixelsPerUnit"/>.</summary>
    public static FP ToQuantumLength2D(float pixels, FP pixelsPerUnit) {
      return FP.FromFloat_UNSAFE(pixels) / pixelsPerUnit;
    }

    /// <summary>The project setting's value, or the default when it is out of range (logged); read on every call.</summary>
    internal static float ReadPixelsPerUnit() {
      var value = (float)ProjectSettings.GetSetting(PixelsPerUnitSetting, DefaultPixelsPerUnit).AsDouble();
      if (!(value >= MinPixelsPerUnit && value <= MaxPixelsPerUnit)) {
        Log.Error(InvalidPixelsPerUnitMessage(value));
        return DefaultPixelsPerUnit;
      }
      return value;
    }

    internal static string InvalidPixelsPerUnitMessage(float value) {
      return FormattableString.Invariant($"The project setting {PixelsPerUnitSetting} is {value}, which is not between {MinPixelsPerUnit} and {MaxPixelsPerUnit}; 2D coordinates use {DefaultPixelsPerUnit} pixels per unit.");
    }
  }
}
