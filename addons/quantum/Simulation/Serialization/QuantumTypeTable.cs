namespace Quantum {
  using System;
  using System.Collections.Generic;
  using System.Reflection;
  using System.Runtime.CompilerServices;

  /// <summary>
  /// The types a serialized type name may resolve to: for a base class or interface, its concrete subtypes. Only
  /// <c>Quantum.Engine</c> and the gameplay simulation assembly (the one this class is compiled into) are scanned, once,
  /// at construction. Names from data are only looked up here; they never reach <see cref="Type.GetType(string)"/> or
  /// assembly loading. Immutable after construction and safe to use from any thread.
  /// </summary>
  public sealed class QuantumTypeTable {
    private static readonly Type[] NoTypes = Array.Empty<Type>();

    private readonly Dictionary<Type, Type[]> _concreteTypes;
    private readonly Dictionary<string, Type> _typesByName;

    /// <summary>
    /// Scans <c>Quantum.Engine</c> and the gameplay simulation assembly.
    /// </summary>
    /// <exception cref="InvalidOperationException">Two concrete types have the same full name.</exception>
    public QuantumTypeTable() {
      var assemblies = new[] { typeof(AssetObject).Assembly, typeof(QuantumTypeTable).Assembly };

      var concrete = new List<Type>();
      _typesByName = new Dictionary<string, Type>(StringComparer.Ordinal);
      foreach (var assembly in assemblies) {
        foreach (var type in assembly.GetTypes()) {
          if (!IsConcrete(type)) {
            continue;
          }
          if (!_typesByName.TryAdd(type.FullName, type)) {
            throw new InvalidOperationException($"The type name '{type.FullName}' is defined in both {_typesByName[type.FullName].Assembly.GetName().Name} and {assembly.GetName().Name}.");
          }
          concrete.Add(type);
        }
      }
      concrete.Sort((a, b) => string.CompareOrdinal(a.FullName, b.FullName));

      var byBase = new Dictionary<Type, List<Type>>();
      foreach (var type in concrete) {
        for (var t = type; t != null; t = t.BaseType) {
          if (IsScanned(t, assemblies)) {
            Add(byBase, t, type);
          }
        }
        foreach (var contract in type.GetInterfaces()) {
          if (IsScanned(contract, assemblies)) {
            Add(byBase, contract, type);
          }
        }
      }

      _concreteTypes = new Dictionary<Type, Type[]>(byBase.Count);
      foreach (var entry in byBase) {
        _concreteTypes.Add(entry.Key, entry.Value.ToArray());
      }
    }

    /// <summary>
    /// The concrete types assignable to <paramref name="baseType"/>, <paramref name="baseType"/> itself included when
    /// it is concrete, ordered by full name. Empty for a type the table does not know.
    /// </summary>
    public IReadOnlyList<Type> GetConcreteTypes(Type baseType) {
      if (baseType == null) {
        throw new ArgumentNullException(nameof(baseType));
      }
      return _concreteTypes.TryGetValue(baseType, out var types) ? types : NoTypes;
    }

    /// <summary>
    /// Resolves <paramref name="fullName"/> (<see cref="Type.FullName"/>) to a concrete type assignable to
    /// <paramref name="baseType"/>. Returns false for any other name: unknown, of an unrelated type, of a type outside
    /// the two assemblies, or with generic arguments or an assembly name.
    /// </summary>
    public bool TryResolve(Type baseType, string fullName, out Type type) {
      if (baseType == null) {
        throw new ArgumentNullException(nameof(baseType));
      }
      if (fullName != null && _typesByName.TryGetValue(fullName, out var found) && baseType.IsAssignableFrom(found)) {
        type = found;
        return true;
      }
      type = null;
      return false;
    }

    private static bool IsConcrete(Type type) {
      return type.IsClass
        && !type.IsAbstract
        && !type.IsGenericType
        && !type.ContainsGenericParameters
        && !type.IsDefined(typeof(CompilerGeneratedAttribute), false);
    }

    private static bool IsScanned(Type type, Assembly[] assemblies) {
      return Array.IndexOf(assemblies, type.Assembly) >= 0;
    }

    private static void Add(Dictionary<Type, List<Type>> byBase, Type baseType, Type type) {
      if (!byBase.TryGetValue(baseType, out var list)) {
        list = new List<Type>();
        byBase.Add(baseType, list);
      }
      list.Add(type);
    }
  }
}
