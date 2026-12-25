#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections;
  using System.Reflection;
  using Photon.Deterministic;

  /// <summary>Copies of assets and conversions between the types of variables and fields.</summary>
  static class BotObjects {
    /// <summary>A new asset with copies of the serialized fields of <paramref name="source"/>, without its GUID.</summary>
    public static AssetObject Copy(AssetObject source) {
      var copy = AssetObject.Create(source.GetType());
      CopyFields(source, copy);
      return copy;
    }

    /// <summary>A new item of the same type with copies of its serialized fields.</summary>
    public static object CopyItem(object source) {
      var copy = Activator.CreateInstance(source.GetType());
      CopyFields(source, copy);
      return copy;
    }

    static void CopyFields(object source, object target) {
      foreach (var field in SerializedFields.Of(source.GetType())) {
        if (field.DeclaringType != typeof(AssetObject)) {
          field.SetValue(target, CopyValue(field.GetValue(source)));
        }
      }
    }

    static object CopyValue(object value) {
      switch (value) {
        case null or string or FP or AssetRef:
          return value;
        case Array array: {
          var copy = Array.CreateInstance(array.GetType().GetElementType(), array.Length);
          for (var i = 0; i < copy.Length; ++i) {
            copy.SetValue(CopyValue(array.GetValue(i)), i);
          }
          return copy;
        }
        case IList list: {
          var copy = (IList)Activator.CreateInstance(list.GetType());
          foreach (var item in list) {
            copy.Add(CopyValue(item));
          }
          return copy;
        }
      }
      var type = value.GetType();
      if (type.IsPrimitive || type.IsEnum) {
        return value;
      }
      // A boxed struct keeps its private fields; a class starts as its constructor leaves it.
      var result = type.IsValueType ? CopyStruct(value) : Activator.CreateInstance(type);
      CopyFields(value, result);
      return result;
    }

    /// <summary>
    /// Whether a field of a node's class is set in the document, as opposed to one that the compiler fills in. The only
    /// hidden one is a response curve's, which has an editor of its own.
    /// </summary>
    public static bool IsEditable(FieldInfo field) {
      if (field.DeclaringType == typeof(AssetObject) || field.FieldType == typeof(BTDataIndex)) {
        return false;
      }
      if (field.DeclaringType == typeof(ResponseCurve) && field.Name == nameof(ResponseCurve.Curve)) {
        return true;
      }
      return !field.IsDefined(typeof(BotSDKHiddenAttribute)) && (field.DeclaringType?.Name, field.Name) is not (
        (nameof(BTComposite), nameof(BTComposite.Children) or nameof(BTComposite.Services))
        or (nameof(BTLeaf), nameof(BTLeaf.Services))
        or (nameof(HFSMLogicalDecision), nameof(HFSMLogicalDecision.Decisions)));
    }

    static readonly MethodInfo MemberwiseCloneMethod = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);

    static object CopyStruct(object value) => MemberwiseCloneMethod.Invoke(value, null);

    public static bool IsAssetRef(Type type) {
      return type == typeof(AssetRef) || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(AssetRef<>));
    }

    public static object NewAssetRef(Type type, AssetGuid guid) {
      var reference = Activator.CreateInstance(type);
      type.GetField(nameof(AssetRef.Id)).SetValue(reference, guid);
      return reference;
    }

    /// <summary>The <c>T</c> of the <see cref="AIParam{T}"/> that <paramref name="type"/> derives from, or null.</summary>
    public static Type ParamValueType(Type type) => GenericArgument(type, typeof(AIParam<>));

    /// <summary>The <c>T</c> of the <see cref="AIFunction{T}"/> that <paramref name="type"/> derives from, or null.</summary>
    public static Type FunctionResultType(Type type) => GenericArgument(type, typeof(AIFunction<>));

    static Type GenericArgument(Type type, Type definition) {
      for (; type != null; type = type.BaseType) {
        if (type.IsGenericType && type.GetGenericTypeDefinition() == definition) {
          return type.GetGenericArguments()[0];
        }
      }
      return null;
    }

    /// <summary>The value of a variable of <paramref name="type"/>, boxed.</summary>
    public static object ValueOf(AIConfig.EValueType type, in AIConfig.Value value) => type switch {
      AIConfig.EValueType.Int => value.Integer,
      AIConfig.EValueType.Bool => value.Boolean,
      AIConfig.EValueType.Byte => value.Byte,
      AIConfig.EValueType.FP => value.FP,
      AIConfig.EValueType.FPVector2 => value.FPVector2,
      AIConfig.EValueType.FPVector3 => value.FPVector3,
      AIConfig.EValueType.String => value.String ?? "",
      AIConfig.EValueType.EntityRef => EntityRef.None,
      AIConfig.EValueType.AssetRef => value.AssetRef,
      _ => null,
    };

    /// <summary>Converts a variable's value to the type of a field: the same type, or between numbers without loss of range.</summary>
    public static bool TryConvert(object value, Type type, out object result) {
      result = null;
      if (value == null) {
        return false;
      }
      if (type == value.GetType()) {
        result = value;
      } else if (value is AssetRef reference && IsAssetRef(type)) {
        result = NewAssetRef(type, reference.Id);
      } else if (type == typeof(FP) && value is int or byte) {
        result = FP.FromRaw(Convert.ToInt64(value) << FP.Precision);
      } else if (value is int or byte or FP && (type == typeof(int) || type == typeof(byte) || type.IsEnum)) {
        var number = value is FP fp ? fp.RawValue >> FP.Precision : Convert.ToInt64(value);
        if (type.IsEnum) {
          result = Enum.ToObject(type, number);
        } else if (type == typeof(int)) {
          result = (int)number;
        } else if (number is >= byte.MinValue and <= byte.MaxValue) {
          result = (byte)number;
        }
      }
      return result != null;
    }
  }
}
#endif
