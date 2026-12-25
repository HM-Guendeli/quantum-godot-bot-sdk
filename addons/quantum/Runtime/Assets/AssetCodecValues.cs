namespace Quantum {
  using System;
  using System.Collections;
  using System.Globalization;
  using Godot;
  using Photon.Deterministic;

  /// <summary>
  /// Converts the values of <see cref="AssetCodecFieldKind.Value"/> and <see cref="AssetCodecFieldKind.ValueArray"/>
  /// fields to Godot variants and back. Reading checks the variant type and the range of every value, because a
  /// <c>.tres</c> file is input like any other; a value that does not fit is rejected, never truncated.
  /// </summary>
  internal static class AssetCodecValues {
    public static Variant ToVariant(AssetCodecField field, object value) {
      switch (field.ValueKind) {
        case AssetCodecValueKind.Bool: return (bool)value;
        case AssetCodecValueKind.Single: return (double)(float)value;
        case AssetCodecValueKind.Double: return (double)value;
        case AssetCodecValueKind.String: return (string)value ?? "";
        default: return ToInt64(field, value);
      }
    }

    public static bool TryFromVariant(AssetCodecField field, Variant variant, out object value, out string error) {
      value = null;
      switch (field.ValueKind) {
        case AssetCodecValueKind.Bool:
          if (variant.VariantType != Variant.Type.Bool) {
            error = Expected("a bool", variant);
            return false;
          }
          value = variant.AsBool();
          break;
        case AssetCodecValueKind.Single:
        case AssetCodecValueKind.Double:
          if (variant.VariantType != Variant.Type.Float && variant.VariantType != Variant.Type.Int) {
            error = Expected("a number", variant);
            return false;
          }
          var number = variant.VariantType == Variant.Type.Float ? variant.AsDouble() : variant.AsInt64();
          if (field.ValueKind == AssetCodecValueKind.Single) {
            value = (float)number;
          } else {
            value = number;
          }
          break;
        case AssetCodecValueKind.String:
          if (variant.VariantType != Variant.Type.String) {
            error = Expected("a string", variant);
            return false;
          }
          value = variant.AsString();
          break;
        default:
          if (variant.VariantType != Variant.Type.Int) {
            error = Expected("an integer", variant);
            return false;
          }
          return TryFromInt64(field, variant.AsInt64(), out value, out error);
      }
      error = null;
      return true;
    }

    public static Variant ToVariantArray(AssetCodecField field, object list) {
      var items = (IList)list;
      var count = items?.Count ?? 0;
      switch (field.VariantType) {
        case Variant.Type.PackedByteArray: {
          if (list is byte[] bytes) {
            return bytes;
          }
          var result = new byte[count];
          for (var i = 0; i < count; ++i) {
            result[i] = field.ValueKind == AssetCodecValueKind.Bool ? ((bool)items[i] ? (byte)1 : (byte)0) : (byte)items[i];
          }
          return result;
        }
        case Variant.Type.PackedInt32Array: {
          if (list is int[] ints) {
            return ints;
          }
          var result = new int[count];
          for (var i = 0; i < count; ++i) {
            result[i] = (int)ToInt64(field, items[i]);
          }
          return result;
        }
        case Variant.Type.PackedInt64Array: {
          if (list is long[] longs) {
            return longs;
          }
          var result = new long[count];
          if (list is FP[] fps) {
            for (var i = 0; i < count; ++i) {
              result[i] = fps[i].RawValue;
            }
          } else {
            for (var i = 0; i < count; ++i) {
              result[i] = ToInt64(field, items[i]);
            }
          }
          return result;
        }
        case Variant.Type.PackedFloat32Array: {
          if (list is float[] floats) {
            return floats;
          }
          var result = new float[count];
          for (var i = 0; i < count; ++i) {
            result[i] = (float)items[i];
          }
          return result;
        }
        case Variant.Type.PackedFloat64Array: {
          if (list is double[] doubles) {
            return doubles;
          }
          var result = new double[count];
          for (var i = 0; i < count; ++i) {
            result[i] = (double)items[i];
          }
          return result;
        }
        default: {
          var result = new string[count];
          for (var i = 0; i < count; ++i) {
            result[i] = (string)items[i] ?? "";
          }
          return result;
        }
      }
    }

    public static bool TryFromVariantArray(AssetCodecField field, Variant variant, out object list, out string error) {
      list = null;
      if (variant.VariantType != field.VariantType) {
        error = Expected(field.VariantType.ToString(), variant);
        return false;
      }

      Array result;
      switch (field.VariantType) {
        case Variant.Type.PackedByteArray: {
          var source = variant.AsByteArray();
          if (field.ValueKind == AssetCodecValueKind.Byte) {
            result = source;
            break;
          }
          var bools = new bool[source.Length];
          for (var i = 0; i < source.Length; ++i) {
            if (source[i] > 1) {
              error = $"element {i}: {source[i]} is not a bool (0 or 1)";
              return false;
            }
            bools[i] = source[i] == 1;
          }
          result = bools;
          break;
        }
        case Variant.Type.PackedInt32Array: {
          var source = variant.AsInt32Array();
          if (field.ElementType == typeof(int)) {
            result = source;
            break;
          }
          if (!TryFromInt64s(field, source.Length, i => source[i], out result, out error)) {
            return false;
          }
          break;
        }
        case Variant.Type.PackedInt64Array: {
          var source = variant.AsInt64Array();
          if (field.ElementType == typeof(long)) {
            result = source;
          } else if (field.ElementType == typeof(FP)) {
            var fps = new FP[source.Length];
            for (var i = 0; i < source.Length; ++i) {
              fps[i] = FP.FromRaw(source[i]);
            }
            result = fps;
          } else if (!TryFromInt64s(field, source.Length, i => source[i], out result, out error)) {
            return false;
          }
          break;
        }
        case Variant.Type.PackedFloat32Array:
          result = variant.AsFloat32Array();
          break;
        case Variant.Type.PackedFloat64Array:
          result = variant.AsFloat64Array();
          break;
        default:
          result = variant.AsStringArray();
          break;
      }

      if (result.Length > AssetPropertyCodec.MaxCount) {
        error = $"{result.Length} elements is more than the limit of {AssetPropertyCodec.MaxCount}";
        return false;
      }
      list = field.IsList ? ToList(field.FieldType, result) : result;
      error = null;
      return true;
    }

    /// <summary>Entity-reference mode: the <c>NodePath</c> of a <c>MapEntityId</c> handle (empty for one that is not a handle).</summary>
    public static Variant ToPathVariant(EntityReferencePaths paths, object id) {
      using var path = new NodePath(paths.GetPath((MapEntityId)id) ?? "");
      return Variant.CreateFrom(path);
    }

    /// <summary>Entity-reference mode: a <c>NodePath</c> becomes the handle of its path.</summary>
    public static bool TryFromPathVariant(EntityReferencePaths paths, Variant variant, out object value, out string error) {
      value = null;
      if (variant.VariantType != Variant.Type.NodePath) {
        error = Expected("a NodePath", variant);
        return false;
      }
      using var path = variant.AsNodePath();
      value = paths.GetId(path.ToString());
      error = null;
      return true;
    }

    /// <summary>Entity-reference mode: an array or list of <c>MapEntityId</c> handles as an <c>Array[NodePath]</c>.</summary>
    public static Variant ToPathArray(EntityReferencePaths paths, object list) {
      var result = new Godot.Collections.Array<NodePath>();
      if (list is IList items) {
        foreach (var id in items) {
          using var path = new NodePath(paths.GetPath((MapEntityId)id) ?? "");
          result.Add(path);
        }
      }
      return Variant.From(result);
    }

    /// <summary>
    /// Entity-reference mode: an array of <c>NodePath</c>s (typed or not) becomes an array or list of
    /// <paramref name="field"/>'s type holding the handles of the paths.
    /// </summary>
    public static bool TryFromPathArray(AssetCodecField field, EntityReferencePaths paths, Variant variant, out object list, out string error) {
      list = null;
      if (variant.VariantType != Variant.Type.Array) {
        error = Expected("an Array of NodePath", variant);
        return false;
      }
      using var items = variant.AsGodotArray();
      if (items.Count > AssetPropertyCodec.MaxCount) {
        error = $"{items.Count} elements is more than the limit of {AssetPropertyCodec.MaxCount}";
        return false;
      }
      var ids = new MapEntityId[items.Count];
      for (var i = 0; i < ids.Length; ++i) {
        var item = items[i];
        if (item.VariantType != Variant.Type.NodePath) {
          error = string.Create(CultureInfo.InvariantCulture, $"element {i}: {Expected("a NodePath", item)}");
          return false;
        }
        using var path = item.AsNodePath();
        ids[i] = paths.GetId(path.ToString());
      }
      list = field.IsList ? ToList(field.FieldType, ids) : ids;
      error = null;
      return true;
    }

    /// <summary>
    /// The 64-bit form of an integer kind, an enum, an FP, a GUID, an asset reference or a <c>MapEntityId</c> (ulong as its
    /// bit pattern).
    /// </summary>
    public static long ToInt64(AssetCodecField field, object value) {
      switch (field.ValueKind) {
        case AssetCodecValueKind.FP: return ((FP)value).RawValue;
        case AssetCodecValueKind.AssetGuid: return ((AssetGuid)value).Value;
        case AssetCodecValueKind.MapEntityId: return ((MapEntityId)value).RawValue;
        case AssetCodecValueKind.AssetRef: return ((AssetGuid)field.RefId.Get(value)).Value;
        default: return ToInt64(field.ValueKind, value);
      }
    }

    /// <summary>The 64-bit form of a boxed integer or enum of <paramref name="kind"/> (ulong as its bit pattern).</summary>
    public static long ToInt64(AssetCodecValueKind kind, object value) {
      // A boxed enum unboxes as its underlying type.
      switch (kind) {
        case AssetCodecValueKind.SByte: return (sbyte)value;
        case AssetCodecValueKind.Byte: return (byte)value;
        case AssetCodecValueKind.Int16: return (short)value;
        case AssetCodecValueKind.UInt16: return (ushort)value;
        case AssetCodecValueKind.Char: return (char)value;
        case AssetCodecValueKind.Int32: return (int)value;
        case AssetCodecValueKind.UInt32: return (uint)value;
        case AssetCodecValueKind.Int64: return (long)value;
        case AssetCodecValueKind.UInt64: return unchecked((long)(ulong)value);
        default: throw new ArgumentOutOfRangeException(nameof(kind), kind, "not an integer kind");
      }
    }

    static bool TryFromInt64(AssetCodecField field, long raw, out object value, out string error) {
      error = null;
      switch (field.ValueKind) {
        case AssetCodecValueKind.FP:
          value = FP.FromRaw(raw);
          return true;
        case AssetCodecValueKind.AssetGuid:
          value = new AssetGuid(raw);
          return true;
        case AssetCodecValueKind.AssetRef:
          value = Activator.CreateInstance(field.ValueType);
          field.RefId.Set(value, new AssetGuid(raw));
          return true;
      }

      if (!InRange(field.ValueKind, raw, out var min, out var max)) {
        value = null;
        error = string.Create(CultureInfo.InvariantCulture, $"{raw} is outside the range of {field.ValueType.Name} ({min} to {max})");
        return false;
      }
      if (field.ValueKind == AssetCodecValueKind.MapEntityId) {
        value = new MapEntityId { RawValue = (int)raw };
        return true;
      }
      if (field.ValueType.IsEnum) {
        value = field.ValueKind == AssetCodecValueKind.UInt64 ? Enum.ToObject(field.ValueType, unchecked((ulong)raw)) : Enum.ToObject(field.ValueType, raw);
        return true;
      }
      switch (field.ValueKind) {
        case AssetCodecValueKind.SByte: value = (sbyte)raw; break;
        case AssetCodecValueKind.Byte: value = (byte)raw; break;
        case AssetCodecValueKind.Int16: value = (short)raw; break;
        case AssetCodecValueKind.UInt16: value = (ushort)raw; break;
        case AssetCodecValueKind.Char: value = (char)raw; break;
        case AssetCodecValueKind.Int32: value = (int)raw; break;
        case AssetCodecValueKind.UInt32: value = (uint)raw; break;
        case AssetCodecValueKind.Int64: value = raw; break;
        default: value = unchecked((ulong)raw); break;
      }
      return true;
    }

    static bool TryFromInt64s(AssetCodecField field, int count, Func<int, long> source, out Array result, out string error) {
      result = Array.CreateInstance(field.ElementType, count);
      var items = (IList)result;
      for (var i = 0; i < count; ++i) {
        if (!TryFromInt64(field, source(i), out var value, out error)) {
          error = $"element {i}: {error}";
          return false;
        }
        items[i] = value;
      }
      error = null;
      return true;
    }

    static bool InRange(AssetCodecValueKind kind, long value, out long min, out long max) {
      switch (kind) {
        case AssetCodecValueKind.SByte: (min, max) = (sbyte.MinValue, sbyte.MaxValue); break;
        case AssetCodecValueKind.Byte: (min, max) = (byte.MinValue, byte.MaxValue); break;
        case AssetCodecValueKind.Int16: (min, max) = (short.MinValue, short.MaxValue); break;
        case AssetCodecValueKind.UInt16: (min, max) = (ushort.MinValue, ushort.MaxValue); break;
        case AssetCodecValueKind.Char: (min, max) = (char.MinValue, char.MaxValue); break;
        case AssetCodecValueKind.Int32:
        case AssetCodecValueKind.MapEntityId: (min, max) = (int.MinValue, int.MaxValue); break;
        case AssetCodecValueKind.UInt32: (min, max) = (uint.MinValue, uint.MaxValue); break;
        default: (min, max) = (long.MinValue, long.MaxValue); break;  // Int64; UInt64 as its bit pattern
      }
      return value >= min && value <= max;
    }

    static IList ToList(Type listType, Array items) {
      var list = (IList)Activator.CreateInstance(listType, items.Length);
      foreach (var item in items) {
        list.Add(item);
      }
      return list;
    }

    static string Expected(string expected, Variant variant) => $"expected {expected}, got {variant.VariantType}";
  }
}
