namespace Quantum {
  using System;
  using System.Collections;
  using System.Globalization;
  using Godot;
  using GDictionary = Godot.Collections.Dictionary;

  /// <summary>
  /// Maps the serialized fields of any object (Unity's rules, <see cref="SerializedFields"/>) to flat Godot properties and
  /// back, so a resource or node can expose them through <c>_GetPropertyList</c>, <c>_Get</c> and <c>_Set</c> and Godot
  /// stores one line per field (R005 F2, R006 F4; <c>docs/architecture/assets-and-baking.md</c>). Property names are
  /// paths relative to the root object: <c>Speed</c>, <c>Nested/V/X</c>, <c>Entries/count</c>, <c>Entries/2/Name</c>,
  /// <c>Shape/__type</c>, <c>Components/0/__type</c>, <c>Table/keys</c>, <c>Table/values</c>, <c>Table/1/Name</c>.
  /// <list type="bullet">
  /// <item><c>bool</c>, integers, enums, <c>float</c>/<c>double</c>, <c>string</c>: <c>BOOL</c>, <c>INT</c> (ulong as its
  ///   bit pattern), <c>FLOAT</c>, <c>STRING</c>; enums with an enum or flags hint.</item>
  /// <item><c>FP</c>: its raw value, hint string <see cref="FpHint"/>. <c>AssetGuid</c>: its value, <see cref="GuidHint"/>.
  ///   <c>AssetRef</c>, <c>AssetRef&lt;T&gt;</c>: the GUID's value, <see cref="AssetRefHintPrefix"/> plus the full name of
  ///   <c>T</c> (<c>AssetObject</c> for the untyped reference).</item>
  /// <item>Arrays and lists of those: one packed array.</item>
  /// <item><c>[Serializable]</c> structs and classes: their fields under <c>Name/</c>; arrays and lists of them:
  ///   <c>Name/count</c> and the elements under <c>Name/&lt;i&gt;/</c>.</item>
  /// <item><c>Dictionary&lt;TKey, TValue&gt;</c> with keys of a value kind but <c>float</c> and <c>double</c>: the keys as
  ///   one packed array <c>Name/keys</c>, in the dictionary's order; values of a value kind as one packed array
  ///   <c>Name/values</c>, other values under <c>Name/&lt;i&gt;</c> as a field of the value type would be.</item>
  /// <item><c>[SerializeReference]</c> fields, arrays and dictionary values: a <c>__type</c> property (full type name, empty
  ///   for null) before the fields. Type names resolve only through <see cref="TypeTable"/>, never through
  ///   <see cref="Type.GetType(string)"/>.</item>
  /// </list>
  /// Fields of other types are reported once as a Godot error and left out. Values read are checked for their variant type
  /// and range. In entity-reference mode (an <see cref="EntityReferencePaths"/> passed to the calls) every
  /// <c>MapEntityId</c> is a <c>NodePath</c> and every packed array of them an <c>Array[NodePath]</c>; otherwise a
  /// <c>MapEntityId</c> is its <c>RawValue</c>. Thread-safe: the per-type models are cached once; an object is changed by
  /// one thread at a time.
  /// </summary>
  public static class AssetPropertyCodec {
    /// <summary>Hint string of an <c>FP</c> property, stored as the raw int64 (DEC-049).</summary>
    public const string FpHint = "quantum_fp";

    /// <summary>Hint string of an <c>AssetGuid</c> property, stored as its int64 value.</summary>
    public const string GuidHint = "quantum_guid";

    /// <summary>Hint string prefix of an asset reference, followed by the full name of the referenced asset type.</summary>
    public const string AssetRefHintPrefix = "quantum_asset_ref:";

    /// <summary>The path token of an array's element count.</summary>
    public const string CountToken = "count";

    /// <summary>The path token of a dictionary's keys, a packed array.</summary>
    public const string KeysToken = "keys";

    /// <summary>The path token of a dictionary's values, a packed array, when they are of a value kind.</summary>
    public const string ValuesToken = "values";

    /// <summary>The path token of a <c>[SerializeReference]</c> value's type.</summary>
    public const string TypeToken = "__type";

    /// <summary>Nesting depth of objects below the root that the codec follows, Unity's serialization depth limit.</summary>
    public const int MaxDepth = 10;

    /// <summary>The largest array or dictionary the codec creates from a property.</summary>
    public const int MaxCount = 1 << 20;

    static readonly Lazy<QuantumTypeTable> Types = new Lazy<QuantumTypeTable>(() => new QuantumTypeTable());

    /// <summary>The types a name in a resource may resolve to: the concrete types of <c>Quantum.Engine</c> and the gameplay assembly.</summary>
    public static QuantumTypeTable TypeTable => Types.Value;

    /// <summary>
    /// The hint string of an entity reference array in entity-reference mode: Godot's <c>TypeString</c> for elements that
    /// are <c>NodePath</c>s limited to <see cref="EntityReferencePaths.ValidTypes"/>.
    /// </summary>
    public static readonly string EntityReferenceArrayHint = string.Create(CultureInfo.InvariantCulture,
      $"{(int)Variant.Type.NodePath}/{(int)PropertyHint.NodePathValidTypes}:{EntityReferencePaths.ValidTypes}");

    /// <summary>Appends the properties of <paramref name="root"/>'s fields to <paramref name="properties"/>, each name prefixed with <paramref name="prefix"/>.</summary>
    public static void AppendProperties(object root, string prefix, Godot.Collections.Array<GDictionary> properties) {
      AppendProperties(root, prefix, properties, null);
    }

    /// <summary>
    /// <see cref="AppendProperties(object, string, Godot.Collections.Array{GDictionary})"/>, in entity-reference mode
    /// when <paramref name="references"/> is not null.
    /// </summary>
    public static void AppendProperties(object root, string prefix, Godot.Collections.Array<GDictionary> properties, EntityReferencePaths references) {
      if (root == null) {
        throw new ArgumentNullException(nameof(root));
      }
      Append(root, prefix ?? "", properties, 0, references);
    }

    /// <summary>Reads the property <paramref name="path"/> of <paramref name="root"/>; false when it is not one.</summary>
    public static bool TryGet(object root, ReadOnlySpan<char> path, out Variant value) {
      return TryGet(root, path, null, out value);
    }

    /// <summary>
    /// <see cref="TryGet(object, ReadOnlySpan{char}, out Variant)"/>, in entity-reference mode when
    /// <paramref name="references"/> is not null.
    /// </summary>
    public static bool TryGet(object root, ReadOnlySpan<char> path, EntityReferencePaths references, out Variant value) {
      if (root == null) {
        throw new ArgumentNullException(nameof(root));
      }
      return TryGet(root, path, 0, references, out value);
    }

    /// <summary>
    /// Sets the property <paramref name="path"/> of <paramref name="root"/> (a class instance, or a boxed struct that is
    /// changed in place). <paramref name="error"/> says why a value was <see cref="AssetPropertyResult.Rejected"/>.
    /// </summary>
    public static AssetPropertyResult TrySet(object root, ReadOnlySpan<char> path, Variant value, out string error) {
      return TrySet(root, path, value, null, out error);
    }

    /// <summary>
    /// <see cref="TrySet(object, ReadOnlySpan{char}, Variant, out string)"/>, in entity-reference mode when
    /// <paramref name="references"/> is not null.
    /// </summary>
    public static AssetPropertyResult TrySet(object root, ReadOnlySpan<char> path, Variant value, EntityReferencePaths references, out string error) {
      if (root == null) {
        throw new ArgumentNullException(nameof(root));
      }
      error = null;
      return TrySet(root, path, value, 0, references, ref error);
    }

    /// <summary>
    /// A deep copy of <paramref name="root"/>'s stored fields: every field the codec stores is copied, every other field
    /// keeps the value a new instance has, as after a save and a load. Each <c>MapEntityId</c> is replaced by
    /// <paramref name="mapEntityId"/>(id, place), where place is its property name after <paramref name="prefix"/>
    /// (<c>Target</c>; an element of a packed array <c>Others/1</c>, of a dictionary's keys or packed values
    /// <c>Table/keys/0</c>, <c>Table/values/0</c>). Godot-free.
    /// </summary>
    /// <exception cref="ArgumentException">Two keys of a dictionary map to the same <c>MapEntityId</c>.</exception>
    public static object Copy(object root, string prefix, Func<MapEntityId, string, MapEntityId> mapEntityId) {
      if (root == null) {
        throw new ArgumentNullException(nameof(root));
      }
      if (mapEntityId == null) {
        throw new ArgumentNullException(nameof(mapEntityId));
      }
      return CopyObject(root, prefix ?? "", mapEntityId, 0);
    }

    /// <summary>
    /// Gives every null field and array element of <paramref name="root"/> whose type is a <c>[Serializable]</c> class
    /// (not <c>[SerializeReference]</c>) a new instance, down to <see cref="MaxDepth"/>, as Unity's serializer never
    /// leaves them null. Arrays, lists, dictionaries and strings that are null stay null: a file load sets them.
    /// </summary>
    public static void CreateMissingObjects(object root) {
      if (root == null) {
        throw new ArgumentNullException(nameof(root));
      }
      CreateMissingObjects(root, 0);
    }

    static void CreateMissingObjects(object obj, int depth) {
      if (depth >= MaxDepth) {
        return;
      }
      foreach (var field in AssetCodecType.Of(obj.GetType()).Fields) {
        if (field.IsPolymorphic) {
          continue;  // null until a __type is picked, as in Unity
        }
        if (field.Kind == AssetCodecFieldKind.Object) {
          var value = field.Get(obj) ?? Activator.CreateInstance(field.FieldType);
          CreateMissingObjects(value, depth + 1);
          field.Set(obj, value);  // a new instance or a boxed struct goes back into its owner
        } else if (field.Kind == AssetCodecFieldKind.ObjectArray && field.Get(obj) is IList items) {
          for (var i = 0; i < items.Count; ++i) {
            var element = items[i] ?? Activator.CreateInstance(field.ElementType);
            CreateMissingObjects(element, depth + 1);
            items[i] = element;
          }
        }
      }
    }

    static void Append(object obj, string prefix, Godot.Collections.Array<GDictionary> properties, int depth, EntityReferencePaths references) {
      foreach (var field in AssetCodecType.Of(obj.GetType()).Fields) {
        AppendValue(field, field.Get(obj), prefix + field.Name, properties, depth, references);
      }
    }

    /// <summary>Appends the properties of <paramref name="value"/>, a value of <paramref name="field"/>, named <paramref name="name"/>.</summary>
    static void AppendValue(AssetCodecField field, object value, string name, Godot.Collections.Array<GDictionary> properties, int depth,
      EntityReferencePaths references) {
      switch (field.Kind) {
        case AssetCodecFieldKind.Value:
        case AssetCodecFieldKind.ValueArray:
          properties.Add(ValueProperty(field, name, references));
          break;

        case AssetCodecFieldKind.Object:
          if (field.IsPolymorphic) {
            properties.Add(Property(name + "/" + TypeToken, Variant.Type.String, PropertyHint.Enum, field.HintString));
          }
          if (value != null && depth < MaxDepth) {
            Append(value, name + "/", properties, depth + 1, references);
          }
          break;

        case AssetCodecFieldKind.ObjectArray: {
          var items = (IList)value;
          var count = items?.Count ?? 0;
          // An INT property with usage ARRAY is the inspector's array editor; class_name is "label,element prefix".
          properties.Add(Property(name + "/" + CountToken, Variant.Type.Int, PropertyHint.None, "",
            PropertyUsageFlags.Default | PropertyUsageFlags.Array, field.Name + "," + name + "/"));
          for (var i = 0; i < count; ++i) {
            var elementName = name + "/" + i.ToString(CultureInfo.InvariantCulture);
            if (field.IsPolymorphic) {
              properties.Add(Property(elementName + "/" + TypeToken, Variant.Type.String, PropertyHint.Enum, field.HintString));
            }
            var element = items[i];
            if (element != null && depth < MaxDepth) {
              Append(element, elementName + "/", properties, depth + 1, references);
            }
          }
          break;
        }

        case AssetCodecFieldKind.Dictionary:
          // The keys and packed values are value arrays: each element is edited as a single field of its kind.
          properties.Add(ValueProperty(field.Keys, name + "/" + KeysToken, references));
          if (field.HasPackedValues) {
            properties.Add(ValueProperty(field.Values, name + "/" + ValuesToken, references));
          } else if (value != null) {
            var entries = ((IDictionary)value).GetEnumerator();
            for (var i = 0; entries.MoveNext(); ++i) {
              AppendValue(field.Values, entries.Value, name + "/" + i.ToString(CultureInfo.InvariantCulture), properties, depth, references);
            }
          }
          break;
      }
    }

    /// <summary>The property of a value or value array field: a node path, or an array of them, for entity references in entity-reference mode.</summary>
    static GDictionary ValueProperty(AssetCodecField field, string name, EntityReferencePaths references) {
      if (!IsEntityReference(field, references)) {
        return Property(name, field.VariantType, field.Hint, field.HintString);
      }
      return field.Kind == AssetCodecFieldKind.Value
        ? Property(name, Variant.Type.NodePath, PropertyHint.NodePathValidTypes, EntityReferencePaths.ValidTypes)
        : Property(name, Variant.Type.Array, PropertyHint.TypeString, EntityReferenceArrayHint);
    }

    /// <summary>A value or value array field of <c>MapEntityId</c>s in entity-reference mode.</summary>
    static bool IsEntityReference(AssetCodecField field, EntityReferencePaths references) {
      return references != null && field.ValueKind == AssetCodecValueKind.MapEntityId;
    }

    /// <summary>The variant of a value or value array field.</summary>
    static Variant ValueToVariant(AssetCodecField field, object value, EntityReferencePaths references) {
      if (IsEntityReference(field, references)) {
        return field.Kind == AssetCodecFieldKind.Value
          ? AssetCodecValues.ToPathVariant(references, value)
          : AssetCodecValues.ToPathArray(references, value);
      }
      return field.Kind == AssetCodecFieldKind.Value ? AssetCodecValues.ToVariant(field, value) : AssetCodecValues.ToVariantArray(field, value);
    }

    /// <summary>The value of a value or value array field from a variant, checked.</summary>
    static bool TryValueFromVariant(AssetCodecField field, Variant variant, EntityReferencePaths references, out object value, out string error) {
      if (IsEntityReference(field, references)) {
        return field.Kind == AssetCodecFieldKind.Value
          ? AssetCodecValues.TryFromPathVariant(references, variant, out value, out error)
          : AssetCodecValues.TryFromPathArray(field, references, variant, out value, out error);
      }
      return field.Kind == AssetCodecFieldKind.Value
        ? AssetCodecValues.TryFromVariant(field, variant, out value, out error)
        : AssetCodecValues.TryFromVariantArray(field, variant, out value, out error);
    }

    static GDictionary Property(string name, Variant.Type type, PropertyHint hint, string hintString,
      PropertyUsageFlags usage = PropertyUsageFlags.Default, string className = "") {
      return new GDictionary {
        { "name", name },
        { "type", (int)type },
        { "hint", (int)hint },
        { "hint_string", hintString },
        { "usage", (int)usage },
        { "class_name", className },
      };
    }

    static bool TryGet(object obj, ReadOnlySpan<char> path, int depth, EntityReferencePaths references, out Variant value) {
      value = default;
      Split(path, out var token, out var rest, out var hasRest);
      var field = AssetCodecType.Of(obj.GetType()).Find(token);
      if (field == null || depth > MaxDepth) {
        return false;
      }
      return TryGetValue(field, field.Get(obj), rest, hasRest, depth, references, out value);
    }

    /// <summary>Reads the property at <paramref name="rest"/> of <paramref name="current"/>, a value of <paramref name="field"/>.</summary>
    static bool TryGetValue(AssetCodecField field, object current, ReadOnlySpan<char> rest, bool hasRest, int depth,
      EntityReferencePaths references, out Variant value) {
      value = default;
      switch (field.Kind) {
        case AssetCodecFieldKind.Value:
        case AssetCodecFieldKind.ValueArray:
          if (hasRest) {
            return false;
          }
          value = ValueToVariant(field, current, references);
          return true;

        case AssetCodecFieldKind.Object:
          if (field.IsPolymorphic && rest.SequenceEqual(TypeToken)) {
            value = TypeName(current);
            return true;
          }
          return current != null && hasRest && TryGet(current, rest, depth + 1, references, out value);

        case AssetCodecFieldKind.ObjectArray: {
          var items = (IList)current;
          Split(rest, out var indexToken, out var elementPath, out var hasElementPath);
          if (!hasRest) {
            return false;
          }
          if (!hasElementPath && indexToken.SequenceEqual(CountToken)) {
            value = items?.Count ?? 0;
            return true;
          }
          if (!hasElementPath || !TryParseIndex(indexToken, items?.Count ?? 0, out var index)) {
            return false;
          }
          var element = items[index];
          if (field.IsPolymorphic && elementPath.SequenceEqual(TypeToken)) {
            value = TypeName(element);
            return true;
          }
          return element != null && TryGet(element, elementPath, depth + 1, references, out value);
        }

        case AssetCodecFieldKind.Dictionary: {
          var dictionary = (IDictionary)current;
          Split(rest, out var entryToken, out var entryPath, out var hasEntryPath);
          if (!hasRest) {
            return false;
          }
          if (!hasEntryPath && entryToken.SequenceEqual(KeysToken)) {
            value = ValueToVariant(field.Keys, KeysOf(field, dictionary), references);
            return true;
          }
          if (field.HasPackedValues) {
            if (hasEntryPath || !entryToken.SequenceEqual(ValuesToken)) {
              return false;
            }
            value = ValueToVariant(field.Values, ValuesOf(field, dictionary), references);
            return true;
          }
          if (!TryParseIndex(entryToken, dictionary?.Count ?? 0, out var index)) {
            return false;
          }
          return TryGetValue(field.Values, EntryAt(dictionary, index).Value, entryPath, hasEntryPath, depth, references, out value);
        }

        default:
          return false;
      }
    }

    static AssetPropertyResult TrySet(object obj, ReadOnlySpan<char> path, Variant value, int depth, EntityReferencePaths references, ref string error) {
      Split(path, out var token, out var rest, out var hasRest);
      var field = AssetCodecType.Of(obj.GetType()).Find(token);
      if (field == null || depth > MaxDepth) {
        return AssetPropertyResult.Unknown;
      }
      // A value or value array is replaced, not changed, so it is not read first.
      var current = field.Kind is AssetCodecFieldKind.Value or AssetCodecFieldKind.ValueArray ? null : field.Get(obj);
      var result = TrySetValue(field, ref current, rest, hasRest, value, depth, references, ref error);
      if (result is AssetPropertyResult.Set or AssetPropertyResult.ListChanged) {
        field.Set(obj, current);  // a new value, a new instance or a boxed struct goes back into its owner
      }
      return result;
    }

    /// <summary>
    /// Sets the property at <paramref name="rest"/> of <paramref name="current"/>, a value of <paramref name="field"/>,
    /// which may be replaced: the caller stores it back when the result is <see cref="AssetPropertyResult.Set"/> or
    /// <see cref="AssetPropertyResult.ListChanged"/>.
    /// </summary>
    static AssetPropertyResult TrySetValue(AssetCodecField field, ref object current, ReadOnlySpan<char> rest, bool hasRest, Variant value,
      int depth, EntityReferencePaths references, ref string error) {
      switch (field.Kind) {
        case AssetCodecFieldKind.Value:
        case AssetCodecFieldKind.ValueArray: {
          if (hasRest) {
            return AssetPropertyResult.Unknown;
          }
          if (!TryValueFromVariant(field, value, references, out var converted, out error)) {
            return AssetPropertyResult.Rejected;
          }
          current = converted;
          return AssetPropertyResult.Set;
        }

        case AssetCodecFieldKind.Object: {
          if (!hasRest) {
            return AssetPropertyResult.Unknown;
          }
          if (field.IsPolymorphic && rest.SequenceEqual(TypeToken)) {
            if (!TryRetype(field.FieldType, current, value, out var retyped, ref error)) {
              return AssetPropertyResult.Rejected;
            }
            if (ReferenceEquals(retyped, current)) {
              return AssetPropertyResult.Set;
            }
            current = retyped;
            return AssetPropertyResult.ListChanged;
          }
          var child = current;
          if (child == null) {
            if (field.IsPolymorphic) {
              return AssetPropertyResult.Unknown;  // no type picked yet
            }
            child = NewObject(field.FieldType);
          }
          var result = TrySet(child, rest, value, depth + 1, references, ref error);
          if (result is AssetPropertyResult.Set or AssetPropertyResult.ListChanged) {
            current = child;
          }
          return result;
        }

        case AssetCodecFieldKind.ObjectArray: {
          if (!hasRest) {
            return AssetPropertyResult.Unknown;
          }
          var items = (IList)current;
          Split(rest, out var indexToken, out var elementPath, out var hasElementPath);
          if (!hasElementPath && indexToken.SequenceEqual(CountToken)) {
            if (value.VariantType != Variant.Type.Int || value.AsInt64() < 0 || value.AsInt64() > MaxCount) {
              error = $"the count must be an integer from 0 to {MaxCount}, got {value}";
              return AssetPropertyResult.Rejected;
            }
            var count = (int)value.AsInt64();
            if (items != null && items.Count == count) {
              return AssetPropertyResult.Set;
            }
            current = Resize(field, items, count);
            return AssetPropertyResult.ListChanged;
          }
          if (!hasElementPath || !TryParseIndex(indexToken, items?.Count ?? 0, out var index)) {
            return AssetPropertyResult.Unknown;
          }
          var element = items[index];
          if (field.IsPolymorphic && elementPath.SequenceEqual(TypeToken)) {
            if (!TryRetype(field.ElementType, element, value, out var retyped, ref error)) {
              return AssetPropertyResult.Rejected;
            }
            if (ReferenceEquals(retyped, element)) {
              return AssetPropertyResult.Set;
            }
            items[index] = retyped;
            return AssetPropertyResult.ListChanged;
          }
          if (element == null) {
            if (field.IsPolymorphic) {
              return AssetPropertyResult.Unknown;  // no type picked yet
            }
            element = NewObject(field.ElementType);
          }
          var result = TrySet(element, elementPath, value, depth + 1, references, ref error);
          if (result is AssetPropertyResult.Set or AssetPropertyResult.ListChanged) {
            items[index] = element;  // a boxed struct or a new instance goes back into the array
          }
          return result;
        }

        case AssetCodecFieldKind.Dictionary: {
          if (!hasRest) {
            return AssetPropertyResult.Unknown;
          }
          var dictionary = (IDictionary)current;
          Split(rest, out var entryToken, out var entryPath, out var hasEntryPath);
          if (!hasEntryPath && entryToken.SequenceEqual(KeysToken)) {
            if (!TryValueFromVariant(field.Keys, value, references, out var keys, out error)
              || !TryRekey(field, dictionary, (Array)keys, out var rekeyed, out error)) {
              return AssetPropertyResult.Rejected;
            }
            if (ReferenceEquals(rekeyed, dictionary)) {
              return AssetPropertyResult.Set;
            }
            current = rekeyed;
            return AssetPropertyResult.ListChanged;
          }
          if (field.HasPackedValues) {
            if (hasEntryPath || !entryToken.SequenceEqual(ValuesToken)) {
              return AssetPropertyResult.Unknown;
            }
            if (!TryValueFromVariant(field.Values, value, references, out var values, out error)) {
              return AssetPropertyResult.Rejected;
            }
            var valueList = (IList)values;
            var keyList = (IList)KeysOf(field, dictionary);
            if (valueList.Count != keyList.Count) {
              error = $"{valueList.Count} values for {keyList.Count} keys";
              return AssetPropertyResult.Rejected;
            }
            for (var i = 0; i < keyList.Count; ++i) {
              dictionary[keyList[i]] = valueList[i];  // replacing a value keeps the order
            }
            return AssetPropertyResult.Set;
          }
          if (!TryParseIndex(entryToken, dictionary?.Count ?? 0, out var index)) {
            return AssetPropertyResult.Unknown;
          }
          var entry = EntryAt(dictionary, index);
          var entryValue = entry.Value;
          var result = TrySetValue(field.Values, ref entryValue, entryPath, hasEntryPath, value, depth, references, ref error);
          if (result is AssetPropertyResult.Set or AssetPropertyResult.ListChanged) {
            dictionary[entry.Key] = entryValue;  // replacing a value keeps the order
          }
          return result;
        }

        default:
          return AssetPropertyResult.Unknown;
      }
    }

    /// <summary>The value for a <c>__type</c> property: the current value if its type is the named one, a new instance, or null for an empty name.</summary>
    static bool TryRetype(Type baseType, object current, Variant value, out object result, ref string error) {
      result = null;
      if (value.VariantType != Variant.Type.String) {
        error = $"expected a type name, got {value.VariantType}";
        return false;
      }
      var name = value.AsString();
      if (name.Length == 0) {
        return true;
      }
      if (!TypeTable.TryResolve(baseType, name, out var type) || !AssetCodecField.IsCreatableObject(type)) {
        error = $"'{name}' is not a concrete [Serializable] type of {baseType.FullName}";
        return false;
      }
      result = current != null && current.GetType() == type ? current : NewObject(type);
      return true;
    }

    /// <summary>
    /// A new object the codec creates for a property: an instance of <paramref name="type"/> with DEC-090's defaults, no
    /// null <c>[Serializable]</c> class fields (<see cref="CreateMissingObjects"/>), as Unity's serializer gives it.
    /// </summary>
    static object NewObject(Type type) {
      var value = Activator.CreateInstance(type);
      CreateMissingObjects(value, 0);
      return value;
    }

    static object Resize(AssetCodecField field, IList items, int count) {
      // A new element is a new struct or class instance with DEC-090's defaults (never null, as in Unity) or, for a
      // [SerializeReference] array, null until its __type is set.
      var element = field.ElementType;
      var create = element.IsValueType || !field.IsPolymorphic;
      if (field.IsList) {
        var list = items ?? (IList)Activator.CreateInstance(field.FieldType);
        while (list.Count > count) {
          list.RemoveAt(list.Count - 1);
        }
        while (list.Count < count) {
          list.Add(create ? NewObject(element) : null);
        }
        return list;
      }
      var array = Array.CreateInstance(element, count);
      var kept = Math.Min(count, items?.Count ?? 0);
      if (kept > 0) {
        Array.Copy((Array)items, array, kept);
      }
      if (create) {
        for (var i = kept; i < count; ++i) {
          array.SetValue(NewObject(element), i);
        }
      }
      return array;
    }

    /// <summary>
    /// The dictionary with the keys <paramref name="keys"/> in their order: <paramref name="dictionary"/> itself when it
    /// has them already, otherwise a new one that keeps the values by position, as a resized array does. A key that is
    /// there twice is an error.
    /// </summary>
    static bool TryRekey(AssetCodecField field, IDictionary dictionary, Array keys, out IDictionary result, out string error) {
      error = null;
      var current = KeysOf(field, dictionary);
      if (dictionary != null && current.Length == keys.Length) {
        var same = true;
        for (var i = 0; same && i < keys.Length; ++i) {
          same = Equals(current.GetValue(i), keys.GetValue(i));
        }
        if (same) {
          result = dictionary;
          return true;
        }
      }
      var values = ValuesOf(field, dictionary);
      result = (IDictionary)Activator.CreateInstance(field.FieldType, keys.Length);
      for (var i = 0; i < keys.Length; ++i) {
        var key = keys.GetValue(i);
        if (result.Contains(key)) {
          error = string.Create(CultureInfo.InvariantCulture, $"element {i}: the key {key} is there twice");
          result = null;
          return false;
        }
        result.Add(key, i < values.Length ? values.GetValue(i) : NewValue(field));
      }
      return true;
    }

    /// <summary>The value of a new dictionary entry, as for a new array element: never null unless it is <c>[SerializeReference]</c>.</summary>
    static object NewValue(AssetCodecField field) {
      var type = field.ElementType;
      if (type == typeof(string)) {
        return "";
      }
      if (type.IsArray) {
        return Array.CreateInstance(type.GetElementType(), 0);
      }
      return type.IsValueType || !field.IsPolymorphic ? NewObject(type) : null;
    }

    /// <summary>The keys of <paramref name="dictionary"/> (none for null) in its order, as an array of the key type.</summary>
    static Array KeysOf(AssetCodecField field, IDictionary dictionary) {
      var keys = Array.CreateInstance(field.Keys.ElementType, dictionary?.Count ?? 0);
      dictionary?.Keys.CopyTo(keys, 0);
      return keys;
    }

    /// <summary>The values of <paramref name="dictionary"/> (none for null) in its order, as an array of the value type.</summary>
    static Array ValuesOf(AssetCodecField field, IDictionary dictionary) {
      var values = Array.CreateInstance(field.ElementType, dictionary?.Count ?? 0);
      dictionary?.Values.CopyTo(values, 0);
      return values;
    }

    /// <summary>
    /// The entry at <paramref name="index"/> (below the count) of <paramref name="dictionary"/>. A <c>Dictionary</c> has
    /// no index, so this walks the entries before it: an asset's dictionary is a lookup table, not a large store.
    /// </summary>
    static DictionaryEntry EntryAt(IDictionary dictionary, int index) {
      var entries = dictionary.GetEnumerator();
      while (entries.MoveNext()) {
        if (index-- == 0) {
          return entries.Entry;
        }
      }
      throw new ArgumentOutOfRangeException(nameof(index));
    }

    /// <summary>A copy of <paramref name="source"/>, a class instance or a boxed struct, with its stored fields copied.</summary>
    static object CopyObject(object source, string prefix, Func<MapEntityId, string, MapEntityId> mapEntityId, int depth) {
      var copy = Activator.CreateInstance(source.GetType());
      foreach (var field in AssetCodecType.Of(source.GetType()).Fields) {
        field.Set(copy, CopyValue(field, field.Get(source), prefix + field.Name, mapEntityId, depth));
      }
      return copy;
    }

    /// <summary>A copy of <paramref name="value"/>, a value of <paramref name="field"/> named <paramref name="name"/>.</summary>
    static object CopyValue(AssetCodecField field, object value, string name, Func<MapEntityId, string, MapEntityId> mapEntityId, int depth) {
      if (value == null) {
        return null;
      }
      switch (field.Kind) {
        case AssetCodecFieldKind.Value:
          // Values are immutable: numbers, strings and the Quantum value structs.
          return field.ValueKind == AssetCodecValueKind.MapEntityId ? mapEntityId((MapEntityId)value, name) : value;

        case AssetCodecFieldKind.ValueArray: {
          var items = (IList)value;
          var copy = field.IsList ? (IList)Activator.CreateInstance(field.FieldType, items.Count) : Array.CreateInstance(field.ElementType, items.Count);
          for (var i = 0; i < items.Count; ++i) {
            var item = field.ValueKind == AssetCodecValueKind.MapEntityId
              ? mapEntityId((MapEntityId)items[i], name + "/" + i.ToString(CultureInfo.InvariantCulture))
              : items[i];
            if (field.IsList) {
              copy.Add(item);
            } else {
              copy[i] = item;
            }
          }
          return copy;
        }

        case AssetCodecFieldKind.Object:
          // Beyond the depth limit nothing is stored, so a copy keeps what a new owner has, as after a load.
          return depth < MaxDepth ? CopyObject(value, name + "/", mapEntityId, depth + 1) : null;

        case AssetCodecFieldKind.ObjectArray: {
          var items = (IList)value;
          var copy = field.IsList ? (IList)Activator.CreateInstance(field.FieldType, items.Count) : Array.CreateInstance(field.ElementType, items.Count);
          for (var i = 0; i < items.Count; ++i) {
            var element = items[i];
            var elementCopy = element != null && depth < MaxDepth
              ? CopyObject(element, name + "/" + i.ToString(CultureInfo.InvariantCulture) + "/", mapEntityId, depth + 1)
              : null;
            if (field.IsList) {
              copy.Add(elementCopy);
            } else if (elementCopy != null) {
              copy[i] = elementCopy;
            }
          }
          return copy;
        }

        case AssetCodecFieldKind.Dictionary: {
          var dictionary = (IDictionary)value;
          var copy = (IDictionary)Activator.CreateInstance(field.FieldType, dictionary.Count);
          var entries = dictionary.GetEnumerator();
          for (var i = 0; entries.MoveNext(); ++i) {
            var index = i.ToString(CultureInfo.InvariantCulture);
            var key = field.Keys.ValueKind == AssetCodecValueKind.MapEntityId
              ? mapEntityId((MapEntityId)entries.Key, name + "/" + KeysToken + "/" + index)
              : entries.Key;
            object entryValue;
            if (field.HasPackedValues) {
              entryValue = field.Values.ValueKind == AssetCodecValueKind.MapEntityId
                ? mapEntityId((MapEntityId)entries.Value, name + "/" + ValuesToken + "/" + index)
                : entries.Value;
            } else {
              entryValue = CopyValue(field.Values, entries.Value, name + "/" + index, mapEntityId, depth);
            }
            if (copy.Contains(key)) {
              throw new ArgumentException($"{name}/{KeysToken}/{index}: the key {key} is there twice in the copy.");
            }
            copy.Add(key, entryValue);
          }
          return copy;
        }

        default:
          return value;
      }
    }

    static string TypeName(object value) => value?.GetType().FullName ?? "";

    static void Split(ReadOnlySpan<char> path, out ReadOnlySpan<char> token, out ReadOnlySpan<char> rest, out bool hasRest) {
      var slash = path.IndexOf('/');
      hasRest = slash >= 0;
      token = hasRest ? path.Slice(0, slash) : path;
      rest = hasRest ? path.Slice(slash + 1) : ReadOnlySpan<char>.Empty;
    }

    /// <summary>A canonical decimal index (no sign, no leading zero) below <paramref name="count"/>.</summary>
    static bool TryParseIndex(ReadOnlySpan<char> token, int count, out int index) {
      index = 0;
      if (token.Length == 0 || token.Length > 7 || (token.Length > 1 && token[0] == '0')) {
        return false;
      }
      foreach (var c in token) {
        if (c < '0' || c > '9') {
          return false;
        }
        index = index * 10 + (c - '0');
      }
      return index < count;
    }
  }
}
