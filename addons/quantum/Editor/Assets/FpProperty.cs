#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Globalization;
  using System.Numerics;
  using Godot;

  /// <summary>
  /// Edits an <c>FP</c> stored as its raw int64 (hint <see cref="AssetPropertyCodec.FpHint"/>, DEC-049) as decimal text.
  /// The text is the shortest decimal that converts back to the same raw value; typed text is converted to the nearest
  /// raw value with exact integer arithmetic, never through a <c>double</c>, so every raw value round-trips. Text that is
  /// not a decimal number or out of range puts the stored value back. Editor main thread.
  /// </summary>
  [Tool]
  public partial class FpProperty : EditorProperty {
    /// <summary>Raw units per 1 (<c>FP.Precision</c> fraction bits).</summary>
    const long One = 1L << 16;

    /// <summary>Fraction digits that always suffice: the nearest five-digit decimal is at most 5·10⁻⁶ away, less than half a raw unit (2⁻¹⁷ ≈ 7.6·10⁻⁶).</summary>
    const int MaxFractionDigits = 5;

    /// <summary>The longest text <see cref="TryParse"/> reads; a raw int64 needs at most 22 characters.</summary>
    const int MaxTextLength = 64;

    static readonly BigInteger MinRaw = long.MinValue;
    static readonly BigInteger MaxRaw = long.MaxValue;

    readonly LineEdit _text = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };

    public FpProperty() {
      AddChild(_text);
      AddFocusable(_text);
      // Signals of a child control, freed with it: C# events are fine here (DEC-082 is about connections we remove).
      _text.TextSubmitted += _ => Commit();
      _text.FocusExited += Commit;
    }

    /// <summary>The text field, for the tests.</summary>
    internal LineEdit TextField => _text;

    public override void _UpdateProperty() {
      _text.Text = Format(GetEditedObject().Get(GetEditedProperty()).AsInt64());
    }

    public override void _SetReadOnly(bool readOnly) {
      _text.Editable = !readOnly;
    }

    /// <summary>
    /// The shortest decimal text (invariant culture, at most five fraction digits) that <see cref="TryParse"/> turns back
    /// into <paramref name="raw"/>.
    /// </summary>
    public static string Format(long raw) {
      var negative = raw < 0;
      var magnitude = negative ? (ulong)(-(raw + 1)) + 1 : (ulong)raw;  // long.MinValue has no positive long
      var integer = magnitude >> 16;
      var fraction = (long)(magnitude & (One - 1));
      var text = (negative ? "-" : "") + integer.ToString(CultureInfo.InvariantCulture);
      if (fraction == 0) {
        return text;
      }
      long scale = 1;
      for (var digits = 1; digits <= MaxFractionDigits; ++digits) {
        scale *= 10;
        var decimals = RoundedQuotient(fraction * scale, One);  // the nearest decimal with this many digits
        if (decimals < scale && RoundedQuotient(decimals * One, scale) == fraction) {
          return text + "." + decimals.ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
        }
      }
      throw new InvalidOperationException("five fraction digits always identify a raw value");
    }

    /// <summary>
    /// Converts decimal text (invariant culture: an optional sign, digits, an optional point and fraction digits,
    /// surrounding white space allowed) to the nearest raw value, halves away from zero. False for any other text and for
    /// a value outside the raw int64 range.
    /// </summary>
    public static bool TryParse(string text, out long raw) {
      raw = 0;
      var s = text.AsSpan().Trim();
      if (s.Length == 0 || s.Length > MaxTextLength) {
        return false;
      }
      var negative = s[0] == '-';
      if (s[0] == '-' || s[0] == '+') {
        s = s.Slice(1);
      }
      BigInteger digits = 0;
      BigInteger scale = 1;
      var anyDigit = false;
      var point = false;
      foreach (var c in s) {
        if (c == '.' && !point) {
          point = true;
        } else if (c >= '0' && c <= '9') {
          digits = digits * 10 + (c - '0');
          anyDigit = true;
          if (point) {
            scale *= 10;
          }
        } else {
          return false;
        }
      }
      if (!anyDigit) {
        return false;
      }
      var magnitude = BigInteger.Divide(digits * (2 * One) + scale, 2 * scale);  // round(digits * One / scale), half up
      var value = negative ? -magnitude : magnitude;
      if (value < MinRaw || value > MaxRaw) {
        return false;
      }
      raw = (long)value;
      return true;
    }

    /// <summary><paramref name="dividend"/> / <paramref name="divisor"/> rounded half up; both non-negative and small enough not to overflow.</summary>
    static long RoundedQuotient(long dividend, long divisor) => (2 * dividend + divisor) / (2 * divisor);

    void Commit() {
      var edited = GetEditedObject();
      if (edited == null) {
        return;  // the inspector let go of the object (the focus can leave after that)
      }
      var stored = edited.Get(GetEditedProperty()).AsInt64();
      if (TryParse(_text.Text, out var raw) && raw != stored) {
        EmitChanged(GetEditedProperty(), raw);
      } else {
        _text.Text = Format(stored);  // the canonical text, or the old value for invalid text
      }
    }
  }
}
#endif
