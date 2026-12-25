namespace Quantum {
  using System;
  using System.Collections.Generic;
  using System.Globalization;
  using System.Linq;
  using System.Reflection;
  using System.Reflection.Emit;
  using Godot;
  using Photon.Deterministic;

  /// <summary>
  /// One serialized field as <see cref="AssetPropertyCodec"/> stores it: its kind, its Godot type and hint, and two
  /// accessors compiled once with <see cref="DynamicMethod"/>. A struct owner is passed boxed and changed in place. The
  /// keys and values of a dictionary field are models of the same kind without accessors. Immutable after construction.
  /// </summary>
  internal sealed class AssetCodecField {
    public readonly string Name;
    public readonly Type FieldType;
    public readonly AssetCodecFieldKind Kind;

    /// <summary>Value and value array fields: the kind of the value or element.</summary>
    public readonly AssetCodecValueKind ValueKind;

    /// <summary>Value and value array fields: the type of the value or element (an enum, <c>AssetRef&lt;T&gt;</c>, ...).</summary>
    public readonly Type ValueType;

    /// <summary>Array fields: the element type. Dictionary fields: the value type.</summary>
    public readonly Type ElementType;

    /// <summary>Array fields: a <c>List&lt;T&gt;</c> rather than a <c>T[]</c>.</summary>
    public readonly bool IsList;

    /// <summary>
    /// Object and object array fields, and dictionary values, marked <c>[SerializeReference]</c>: a <c>__type</c> property
    /// picks the type.
    /// </summary>
    public readonly bool IsPolymorphic;

    /// <summary>The Godot type of the property (value and value array fields).</summary>
    public readonly Variant.Type VariantType;

    /// <summary>
    /// Value fields: the value's hint (enum, range, the Quantum hint strings). Value arrays: <c>TypeString</c> with the
    /// hint of one element, or none. Object fields: the <c>__type</c> dropdown's hint string.
    /// </summary>
    public readonly PropertyHint Hint;
    public readonly string HintString;

    /// <summary>Asset reference values: the <c>Id</c> field of the reference struct.</summary>
    public readonly AssetCodecField RefId;

    /// <summary>Dictionary fields: the keys, a value array of the key type.</summary>
    public readonly AssetCodecField Keys;

    /// <summary>
    /// Dictionary fields: a value array of the value type when <see cref="HasPackedValues"/>, otherwise the model of one
    /// value, which is stored like a field of the value type.
    /// </summary>
    public readonly AssetCodecField Values;

    /// <summary>Dictionary fields: the values are of a value kind and stored as one packed array.</summary>
    public readonly bool HasPackedValues;

    /// <summary>Unsupported fields: why the codec cannot store it.</summary>
    public readonly string Problem;

    readonly Func<object, object> _get;
    readonly Action<object, object> _set;

    public AssetCodecField(FieldInfo field, QuantumTypeTable types)
      : this(field.Name, field.FieldType, field.IsDefined(typeof(SerializeReference), false), types) {
      if (Kind != AssetCodecFieldKind.Unsupported) {
        _get = CompileGetter(field);
        _set = CompileSetter(field);
      }
    }

    /// <summary>The model of a value of <paramref name="type"/>; without accessors unless a field constructor adds them.</summary>
    AssetCodecField(string name, Type type, bool polymorphic, QuantumTypeTable types) {
      Name = name;
      FieldType = type;
      IsPolymorphic = polymorphic;
      Hint = PropertyHint.None;
      HintString = "";

      ElementType = GetElementType(FieldType, out IsList);
      if (IsDictionary(FieldType)) {
        var arguments = FieldType.GetGenericArguments();
        ElementType = arguments[1];
        Keys = new AssetCodecField(name, arguments[0].MakeArrayType(), false, types);
        HasPackedValues = !IsPolymorphic && TryGetValueKind(ElementType, out _);
        Values = new AssetCodecField(name, HasPackedValues ? ElementType.MakeArrayType() : ElementType, IsPolymorphic, types);
        if (Keys.Kind != AssetCodecFieldKind.ValueArray || Keys.ValueKind is AssetCodecValueKind.Single or AssetCodecValueKind.Double) {
          Kind = AssetCodecFieldKind.Unsupported;
          Problem = $"its key type {Describe(arguments[0])} is not an integer, an enum, a string, an FP, a GUID, an asset reference or a MapEntityId";
        } else if (Values.Kind == AssetCodecFieldKind.Unsupported) {
          Kind = AssetCodecFieldKind.Unsupported;
          Problem = $"its values: {Values.Problem}";
        } else {
          Kind = AssetCodecFieldKind.Dictionary;
        }
      } else if (ElementType != null) {
        if (!IsPolymorphic && TryGetValueKind(ElementType, out ValueKind)) {
          Kind = AssetCodecFieldKind.ValueArray;
          ValueType = ElementType;
          VariantType = PackedVariantType(ValueKind);
          (Hint, HintString) = ElementHint(ValueHint(ValueKind, ElementType));
        } else if (IsPolymorphic ? CanHoldReference(ElementType) : IsCreatableObject(ElementType)) {
          Kind = AssetCodecFieldKind.ObjectArray;
          HintString = IsPolymorphic ? TypeHint(ElementType, types) : "";
        } else {
          Kind = AssetCodecFieldKind.Unsupported;
          Problem = "its element type " + (LibraryProblem(ElementType)
            ?? $"{Describe(ElementType)} is not a value, a [Serializable] type or a [SerializeReference] base");
        }
      } else if (!IsPolymorphic && TryGetValueKind(FieldType, out ValueKind)) {
        Kind = AssetCodecFieldKind.Value;
        ValueType = FieldType;
        VariantType = ValueVariantType(ValueKind);
        (Hint, HintString) = ValueHint(ValueKind, FieldType);
        if (ValueKind == AssetCodecValueKind.AssetRef) {
          RefId = AssetCodecType.Of(FieldType).Find(nameof(AssetRef.Id));
        }
      } else if (IsPolymorphic ? CanHoldReference(FieldType) : IsCreatableObject(FieldType)) {
        Kind = AssetCodecFieldKind.Object;
        HintString = IsPolymorphic ? TypeHint(FieldType, types) : "";
      } else {
        Kind = AssetCodecFieldKind.Unsupported;
        Problem = IsPolymorphic
          ? "[SerializeReference] needs a class or interface type"
          : LibraryProblem(FieldType) ?? $"{Describe(FieldType)} is not a value or a creatable [Serializable] type";
      }

      // Arrays of asset references need the Id field of the element type.
      if (Kind == AssetCodecFieldKind.ValueArray && ValueKind == AssetCodecValueKind.AssetRef) {
        RefId = AssetCodecType.Of(ElementType).Find(nameof(AssetRef.Id));
      }
    }

    public object Get(object owner) => _get(owner);

    public void Set(object owner, object value) => _set(owner, value);

    /// <summary>The element type of a one-dimensional array or a <c>List&lt;T&gt;</c>, otherwise null.</summary>
    static Type GetElementType(Type type, out bool isList) {
      isList = false;
      if (type.IsArray) {
        return type.IsSZArray ? type.GetElementType() : null;
      }
      if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>)) {
        isList = true;
        return type.GetGenericArguments()[0];
      }
      return null;
    }

    static bool IsDictionary(Type type) {
      return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>);
    }

    static bool TryGetValueKind(Type type, out AssetCodecValueKind kind) {
      if (type == typeof(FP)) {
        kind = AssetCodecValueKind.FP;
      } else if (type == typeof(AssetGuid)) {
        kind = AssetCodecValueKind.AssetGuid;
      } else if (type == typeof(MapEntityId)) {
        kind = AssetCodecValueKind.MapEntityId;
      } else if (type == typeof(AssetRef) || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(AssetRef<>))) {
        kind = AssetCodecValueKind.AssetRef;
      } else if (type == typeof(string)) {
        kind = AssetCodecValueKind.String;
      } else {
        switch (Type.GetTypeCode(type)) {  // an enum has the code of its underlying type
          case TypeCode.Boolean: kind = AssetCodecValueKind.Bool; break;
          case TypeCode.SByte: kind = AssetCodecValueKind.SByte; break;
          case TypeCode.Byte: kind = AssetCodecValueKind.Byte; break;
          case TypeCode.Int16: kind = AssetCodecValueKind.Int16; break;
          case TypeCode.UInt16: kind = AssetCodecValueKind.UInt16; break;
          case TypeCode.Char: kind = AssetCodecValueKind.Char; break;
          case TypeCode.Int32: kind = AssetCodecValueKind.Int32; break;
          case TypeCode.UInt32: kind = AssetCodecValueKind.UInt32; break;
          case TypeCode.Int64: kind = AssetCodecValueKind.Int64; break;
          case TypeCode.UInt64: kind = AssetCodecValueKind.UInt64; break;
          case TypeCode.Single: kind = AssetCodecValueKind.Single; break;
          case TypeCode.Double: kind = AssetCodecValueKind.Double; break;
          default:
            kind = default;
            return false;
        }
      }
      return true;
    }

    /// <summary>
    /// A <c>[Serializable]</c> struct, or a class the codec can create (not abstract, with a parameterless constructor),
    /// that is not an asset, a delegate, an array, or a type of the .NET library or derived from one.
    /// </summary>
    internal static bool IsCreatableObject(Type type) {
      if (type.IsPrimitive || type.IsEnum || type.IsPointer || type.IsArray || type.IsByRefLike || type.IsInterface
        || type.ContainsGenericParameters || LibraryBase(type) != null
        || typeof(Delegate).IsAssignableFrom(type) || typeof(AssetObject).IsAssignableFrom(type)
        || !type.IsDefined(typeof(SerializableAttribute), false)) {
        return false;
      }
      return type.IsValueType || (!type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null);
    }

    /// <summary>
    /// <paramref name="type"/> itself or the first of its base classes (other than <c>object</c> and <c>ValueType</c>)
    /// that is a type of the .NET library, or null. A type of the .NET library has a <c>System</c> or <c>Microsoft</c>
    /// namespace (or one below them), which .NET reserves for itself, whichever assembly holds it. Apart from the value
    /// kinds, <c>List&lt;T&gt;</c> and <c>Dictionary&lt;TKey, TValue&gt;</c>, the codec stores none of them, nor classes
    /// derived from them: the library's own fields are not serialized, so a <c>class Table : Dictionary&lt;int, int&gt;</c>
    /// would lose its entries.
    /// </summary>
    static Type LibraryBase(Type type) {
      if (IsLibraryNamespace(type.Namespace)) {
        return type;
      }
      for (var t = type.BaseType; t != null && t != typeof(object) && t != typeof(ValueType); t = t.BaseType) {
        if (IsLibraryNamespace(t.Namespace)) {
          return t;
        }
      }
      return null;
    }

    /// <summary>Why <paramref name="type"/> is not stored as a type of the .NET library (<see cref="LibraryBase"/>), or null.</summary>
    static string LibraryProblem(Type type) {
      var library = LibraryBase(type);
      return library == null ? null
        : library == type ? $"{Describe(type)} is a type of the .NET library"
        : $"{Describe(type)} derives from {Describe(library)}, a type of the .NET library";
    }

    static bool IsLibraryNamespace(string ns) {
      return ns != null && (IsNamespaceOrBelow(ns, "System") || IsNamespaceOrBelow(ns, "Microsoft"));
    }

    static bool IsNamespaceOrBelow(string ns, string root) {
      return ns.StartsWith(root, StringComparison.Ordinal) && (ns.Length == root.Length || ns[root.Length] == '.');
    }

    /// <summary>The declared type of a <c>[SerializeReference]</c> field: a class or an interface.</summary>
    static bool CanHoldReference(Type type) {
      return (type.IsClass || type.IsInterface) && !type.IsArray && !type.ContainsGenericParameters && type != typeof(string)
        && !typeof(Delegate).IsAssignableFrom(type) && !typeof(AssetObject).IsAssignableFrom(type);
    }

    /// <summary>The <c>__type</c> dropdown: empty (null) and the creatable concrete types of the table.</summary>
    static string TypeHint(Type baseType, QuantumTypeTable types) {
      return "," + string.Join(",", types.GetConcreteTypes(baseType).Where(IsCreatableObject).Select(t => t.FullName));
    }

    static Variant.Type ValueVariantType(AssetCodecValueKind kind) {
      switch (kind) {
        case AssetCodecValueKind.Bool: return Variant.Type.Bool;
        case AssetCodecValueKind.Single:
        case AssetCodecValueKind.Double: return Variant.Type.Float;
        case AssetCodecValueKind.String: return Variant.Type.String;
        default: return Variant.Type.Int;
      }
    }

    static Variant.Type PackedVariantType(AssetCodecValueKind kind) {
      switch (kind) {
        case AssetCodecValueKind.Bool:
        case AssetCodecValueKind.Byte: return Variant.Type.PackedByteArray;
        case AssetCodecValueKind.SByte:
        case AssetCodecValueKind.Int16:
        case AssetCodecValueKind.UInt16:
        case AssetCodecValueKind.Char:
        case AssetCodecValueKind.Int32:
        case AssetCodecValueKind.MapEntityId: return Variant.Type.PackedInt32Array;
        case AssetCodecValueKind.Single: return Variant.Type.PackedFloat32Array;
        case AssetCodecValueKind.Double: return Variant.Type.PackedFloat64Array;
        case AssetCodecValueKind.String: return Variant.Type.PackedStringArray;
        default: return Variant.Type.PackedInt64Array;
      }
    }

    static (PropertyHint, string) ValueHint(AssetCodecValueKind kind, Type type) {
      if (type.IsEnum) {
        var flags = type.IsDefined(typeof(FlagsAttribute), false);
        var items = Enum.GetValues(type).Cast<object>()
          .Select(v => (Name: Enum.GetName(type, v), Value: AssetCodecValues.ToInt64(kind, v)))
          .Where(v => !flags || v.Value != 0)
          .Select(v => v.Name + ":" + v.Value.ToString(CultureInfo.InvariantCulture));
        return (flags ? PropertyHint.Flags : PropertyHint.Enum, string.Join(",", items));
      }
      switch (kind) {
        case AssetCodecValueKind.FP: return (PropertyHint.None, AssetPropertyCodec.FpHint);
        case AssetCodecValueKind.AssetGuid: return (PropertyHint.None, AssetPropertyCodec.GuidHint);
        case AssetCodecValueKind.AssetRef: {
          var target = type.IsGenericType ? type.GetGenericArguments()[0] : typeof(AssetObject);
          return (PropertyHint.None, AssetPropertyCodec.AssetRefHintPrefix + target.FullName);
        }
        case AssetCodecValueKind.SByte: return Range(sbyte.MinValue, sbyte.MaxValue);
        case AssetCodecValueKind.Byte: return Range(byte.MinValue, byte.MaxValue);
        case AssetCodecValueKind.Int16: return Range(short.MinValue, short.MaxValue);
        case AssetCodecValueKind.UInt16: return Range(ushort.MinValue, ushort.MaxValue);
        case AssetCodecValueKind.Char: return Range(char.MinValue, char.MaxValue);
        case AssetCodecValueKind.Int32:
        case AssetCodecValueKind.MapEntityId: return Range(int.MinValue, int.MaxValue);
        case AssetCodecValueKind.UInt32: return Range(uint.MinValue, uint.MaxValue);
        default: return (PropertyHint.None, "");
      }
    }

    /// <summary>
    /// The hint of a packed array whose elements have <paramref name="element"/>'s hint, Godot's <c>TypeString</c>
    /// <c>"&lt;element type&gt;/&lt;element hint&gt;:&lt;element hint string&gt;"</c>: Godot's array editor then edits each
    /// element as a single property of that hint, through the inspector plugins (<c>quantum_fp</c> and the other Quantum
    /// hints get their editors). Only integer kinds have a hint, so the element type is <c>INT</c>, the type the packed
    /// integer arrays hold; the stored array is unchanged. None for elements without a hint.
    /// </summary>
    static (PropertyHint, string) ElementHint((PropertyHint Hint, string HintString) element) {
      if (element.Hint == PropertyHint.None && element.HintString.Length == 0) {
        return (PropertyHint.None, "");
      }
      return (PropertyHint.TypeString,
        string.Create(CultureInfo.InvariantCulture, $"{(int)Variant.Type.Int}/{(int)element.Hint}:{element.HintString}"));
    }

    static (PropertyHint, string) Range(long min, long max) {
      return (PropertyHint.Range, string.Create(CultureInfo.InvariantCulture, $"{min},{max}"));
    }

    static string Describe(Type type) => type.FullName ?? type.Name;

    // The accessors are dynamic methods of this (game) assembly's module: they hold types of its own load context only
    // and are collected with it, so an editor reload can unload the game assembly (PL section 8).
    static Func<object, object> CompileGetter(FieldInfo field) {
      var method = new DynamicMethod("get_" + field.Name, typeof(object), new[] { typeof(object) }, typeof(AssetCodecField).Module, true);
      var il = method.GetILGenerator();
      EmitOwner(il, field.DeclaringType);
      il.Emit(OpCodes.Ldfld, field);
      if (field.FieldType.IsValueType) {
        il.Emit(OpCodes.Box, field.FieldType);
      }
      il.Emit(OpCodes.Ret);
      return method.CreateDelegate<Func<object, object>>();
    }

    static Action<object, object> CompileSetter(FieldInfo field) {
      var method = new DynamicMethod("set_" + field.Name, null, new[] { typeof(object), typeof(object) }, typeof(AssetCodecField).Module, true);
      var il = method.GetILGenerator();
      EmitOwner(il, field.DeclaringType);
      il.Emit(OpCodes.Ldarg_1);
      il.Emit(OpCodes.Unbox_Any, field.FieldType);
      il.Emit(OpCodes.Stfld, field);
      il.Emit(OpCodes.Ret);
      return method.CreateDelegate<Action<object, object>>();
    }

    /// <summary>Loads the owner: the address inside the box for a struct, so a set changes the boxed value.</summary>
    static void EmitOwner(ILGenerator il, Type owner) {
      il.Emit(OpCodes.Ldarg_0);
      il.Emit(owner.IsValueType ? OpCodes.Unbox : OpCodes.Castclass, owner);
    }
  }
}
