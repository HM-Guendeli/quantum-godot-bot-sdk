namespace Quantum {
  using System;
  using System.Collections.Generic;
  using System.Globalization;
  using System.Linq;
  using Godot;
  using Quantum.Prototypes;
  using GDictionary = Godot.Collections.Dictionary;

  /// <summary>
  /// Makes its parent node a Quantum entity (DEC-056, R006 F3): the baker turns it into one entity prototype from its
  /// <see cref="Components"/>, its physics settings and the implicit components of the scene: a transform from a
  /// <c>Node2D</c> or <c>Node3D</c> parent and, on a root prototype node, the self-view from the scene's root
  /// <c>QuantumEntityView</c>. The list's entity references are node paths relative to this node.
  /// <see cref="PrototypeGuid"/> identifies the entity prototype a root prototype node bakes to.
  /// <para>
  /// The physics components that Unity's <c>QuantumEntityPrototype</c> edits on itself are node properties here, in
  /// one inspector group per Quantum component, each with an enable checkbox on its header: <c>PhysicsCollider3D</c>,
  /// <c>PhysicsBody3D</c> and <c>PhysicsCallbacks3D</c> under a <c>Node3D</c>, the <c>2D</c> ones under a
  /// <c>Node2D</c>. Their fields are the engine prototypes' fields through <see cref="AssetPropertyCodec"/>
  /// (<c>PhysicsCollider3D/ShapeConfig/BoxExtents/X</c>), stored only while the group is enabled. The inspector shows the
  /// fields of the picked shape type and inertia mode (<see cref="PhysicsShapeFields"/>); the others stay stored. A
  /// group of the other dimension is listed only while it is enabled, with a warning, so nothing is lost silently.
  /// </para>
  /// <para>
  /// Authoring data only: the node does no work outside the editor (no <c>_Ready</c>, no processing) and is removed
  /// from exported scenes. In the editor it joins <see cref="EditorGroup"/> (the 2D shape drawing finds it there), asks
  /// its <c>Node3D</c> parent to redraw its gizmos when a physics value changes, and shows configuration warnings for a
  /// second prototype node under the same parent and physics settings that do not bake as they read (<see cref="PhysicsIssues"/>). Main thread only.
  /// </para>
  /// </summary>
  [Tool, GlobalClass]
  public partial class QuantumEntityPrototype : Node, ISerializationListener {
    /// <summary>The editor-only group of the prototype nodes in the edited scene; not saved.</summary>
    internal const string EditorGroup = "_quantum_entity_prototypes";

    /// <summary>The path token of a group's enable checkbox, <c>PhysicsCollider3D/Enabled</c>; an editor property, never stored.</summary>
    internal const string EnabledToken = "Enabled";

    const string ShapeTypeField = nameof(Shape3DConfig.ShapeType);
    const string InertiaModeField = nameof(PhysicsBody3DPrototype.InertiaMode);

    /// <summary>The groups: the codec root's fields, 2D first, each with the parent type it bakes under.</summary>
    static readonly (string Name, Type Type, bool Is3D)[] Groups = {
      (nameof(QuantumEntityPrototypePhysics.PhysicsCollider2D), typeof(PhysicsCollider2DPrototype), false),
      (nameof(QuantumEntityPrototypePhysics.PhysicsBody2D), typeof(PhysicsBody2DPrototype), false),
      (nameof(QuantumEntityPrototypePhysics.PhysicsCallbacks2D), typeof(PhysicsCallbacks2DPrototype), false),
      (nameof(QuantumEntityPrototypePhysics.PhysicsCollider3D), typeof(PhysicsCollider3DPrototype), true),
      (nameof(QuantumEntityPrototypePhysics.PhysicsBody3D), typeof(PhysicsBody3DPrototype), true),
      (nameof(QuantumEntityPrototypePhysics.PhysicsCallbacks3D), typeof(PhysicsCallbacks3DPrototype), true),
    };

    QuantumEntityPrototypePhysics _physics = new QuantumEntityPrototypePhysics();

    /// <summary>The physics values across an editor assembly reload.</summary>
    GDictionary _reloadState;

    /// <summary>The entity's explicit component prototypes; may be shared with other prototype nodes.</summary>
    [Export]
    public QuantumComponentList Components { get; set; }

    /// <summary>
    /// The GUID (<c>AssetGuid.Value</c>) of the <c>EntityPrototype</c> a root prototype node bakes to; unused on other prototype
    /// nodes. Assigned to the root prototype node when the scene is saved.
    /// </summary>
    [Export(PropertyHint.None, AssetPropertyCodec.GuidHint)]
    public long PrototypeGuid { get; set; }

    /// <summary>
    /// Whether the entity gets the transform of its <c>Node2D</c> or <c>Node3D</c> parent (<c>Transform2D</c> or
    /// <c>Transform3D</c>), as Unity's transform mode. A transform is optional in Quantum; the physics groups need it, so
    /// they are hidden and not baked while it is off. On by default; a parent that is neither gives no transform.
    /// </summary>
    [Export]
    public bool Transform {
      get => _transform;
      set { _transform = value; Changed(true); }
    }

    bool _transform = true;

    /// <summary>The <c>PhysicsCollider2D</c> group under a <c>Node2D</c> parent; null while disabled. Values are unscaled: the baker applies the entity node's scale.</summary>
    public PhysicsCollider2DPrototype PhysicsCollider2D {
      get => _physics.PhysicsCollider2D;
      set { _physics.PhysicsCollider2D = value; Changed(true); }
    }

    /// <summary>The <c>PhysicsBody2D</c> group; null while disabled. Baked only with a collider that is no trigger, as in Unity.</summary>
    public PhysicsBody2DPrototype PhysicsBody2D {
      get => _physics.PhysicsBody2D;
      set { _physics.PhysicsBody2D = value; Changed(true); }
    }

    /// <summary>The <c>PhysicsCallbacks2D</c> group; null while disabled. Baked only with a collider.</summary>
    public PhysicsCallbacks2DPrototype PhysicsCallbacks2D {
      get => _physics.PhysicsCallbacks2D;
      set { _physics.PhysicsCallbacks2D = value; Changed(true); }
    }

    /// <summary>The <c>PhysicsCollider3D</c> group under a <c>Node3D</c> parent; null while disabled. Values are unscaled: the baker applies the entity node's scale.</summary>
    public PhysicsCollider3DPrototype PhysicsCollider3D {
      get => _physics.PhysicsCollider3D;
      set { _physics.PhysicsCollider3D = value; Changed(true); }
    }

    /// <summary>The <c>PhysicsBody3D</c> group; null while disabled. Baked only with a collider that is no trigger, as in Unity.</summary>
    public PhysicsBody3DPrototype PhysicsBody3D {
      get => _physics.PhysicsBody3D;
      set { _physics.PhysicsBody3D = value; Changed(true); }
    }

    /// <summary>The <c>PhysicsCallbacks3D</c> group; null while disabled. Baked only with a collider.</summary>
    public PhysicsCallbacks3DPrototype PhysicsCallbacks3D {
      get => _physics.PhysicsCallbacks3D;
      set { _physics.PhysicsCallbacks3D = value; Changed(true); }
    }

    /// <summary>
    /// The dimension of the entity's transform: 3 under a <c>Node3D</c>, 2 under a <c>Node2D</c>, 0 under another parent or
    /// with <see cref="Transform"/> off.
    /// </summary>
    internal int Dimension => Transform == false ? 0 : GetParent() switch { Node3D => 3, Node2D => 2, _ => 0 };

    /// <summary>
    /// Whether <paramref name="node"/> is an entity node: it has a <see cref="QuantumEntityPrototype"/> child (a scene as
    /// authored; exported scenes have none).
    /// </summary>
    internal static bool IsEntityNode(Node node) {
      for (int i = 0, count = node.GetChildCount(); i < count; ++i) {
        if (node.GetChild(i) is QuantumEntityPrototype) {
          return true;
        }
      }
      return false;
    }

    public override void _EnterTree() {
      if (Engine.IsEditorHint()) {
        AddToGroup(EditorGroup);
      }
    }

    public override string[] _GetConfigurationWarnings() {
      var warnings = new List<string>();
      var parent = GetParent();
      if (parent != null && parent.GetChildren().Count(child => child is QuantumEntityPrototype) > 1) {
        warnings.Add("Another QuantumEntityPrototype has the same parent; an entity node has one prototype node.");
      }
      warnings.AddRange(PhysicsIssues().Select(issue => issue.Message));
      return warnings.ToArray();
    }

    /// <summary>
    /// The physics settings that do not bake as they read, as complete sentences: errors stop the bake (a shape type a
    /// dynamic entity cannot have), warnings name what the baker leaves out, as Unity does (a group of the other
    /// dimension, a body or callbacks without collider, a body on a trigger) or a collider without a shape type.
    /// </summary>
    internal List<(bool Error, string Message)> PhysicsIssues() {
      var issues = new List<(bool, string)>();
      var dimension = Dimension;
      var collider2D = _physics.PhysicsCollider2D;
      var body2D = _physics.PhysicsBody2D;
      GroupIssues(issues, dimension == 2, "2D", Transform ? "the parent is no Node2D" : "Transform is off", collider2D, collider2D?.IsTrigger == true, body2D, _physics.PhysicsCallbacks2D);
      if (dimension == 2 && collider2D != null) {
        ShapeIssues2D(issues, $"{nameof(PhysicsCollider2D)}.{nameof(PhysicsCollider2DPrototype.ShapeConfig)}", collider2D.ShapeConfig);
        if (!collider2D.IsTrigger && body2D?.InertiaMode == PhysicsBodyInertiaMode.ParametricShape) {
          ShapeIssues2D(issues, $"{nameof(PhysicsBody2D)}.{nameof(PhysicsBody2DPrototype.ParametricInertiaShape)}", body2D.ParametricInertiaShape);
        }
      }
      var collider3D = _physics.PhysicsCollider3D;
      var body3D = _physics.PhysicsBody3D;
      GroupIssues(issues, dimension == 3, "3D", Transform ? "the parent is no Node3D" : "Transform is off", collider3D, collider3D?.IsTrigger == true, body3D, _physics.PhysicsCallbacks3D);
      if (dimension == 3 && collider3D != null) {
        ShapeIssues3D(issues, $"{nameof(PhysicsCollider3D)}.{nameof(PhysicsCollider3DPrototype.ShapeConfig)}", collider3D.ShapeConfig);
        if (!collider3D.IsTrigger && body3D?.InertiaMode == PhysicsBodyInertiaMode.ParametricShape) {
          ShapeIssues3D(issues, $"{nameof(PhysicsBody3D)}.{nameof(PhysicsBody3DPrototype.ParametricInertiaShape)}", body3D.ParametricInertiaShape);
        }
      }
      return issues;
    }

    static void GroupIssues(List<(bool, string)> issues, bool baked, string suffix, string notBakedReason, object collider, bool trigger, object body,
      object callbacks) {
      var colliderName = "PhysicsCollider" + suffix;
      var bodyName = "PhysicsBody" + suffix;
      var callbacksName = "PhysicsCallbacks" + suffix;
      if (!baked) {
        foreach (var (name, value) in new[] { (colliderName, collider), (bodyName, body), (callbacksName, callbacks) }) {
          if (value != null) {
            issues.Add((false, $"{name} is enabled, but {notBakedReason}, so it is not baked. Disable it."));
          }
        }
        return;
      }
      if (collider == null) {
        if (body != null) {
          issues.Add((false, $"{bodyName} is enabled without {colliderName}, so it is not baked. Enable {colliderName}."));
        }
        if (callbacks != null) {
          issues.Add((false, $"{callbacksName} is enabled without {colliderName}, so it is not baked. Enable {colliderName}."));
        }
      } else if (trigger && body != null) {
        issues.Add((false, $"{bodyName} is not baked because {colliderName} is a trigger. Clear IsTrigger or disable {bodyName}."));
      }
    }

    static void ShapeIssues2D(List<(bool, string)> issues, string what, Shape2DConfig shape) {
      if (shape == null || shape.ShapeType == Shape2DType.None) {
        issues.Add((false, $"{what} has no shape type."));
        return;
      }
      if (shape.ShapeType != Shape2DType.Compound || shape.CompoundShapes == null) {
        return;
      }
      for (var i = 0; i < shape.CompoundShapes.Length; ++i) {
        if (!PhysicsShapeFields.IsAllowed(shape.CompoundShapes[i].ShapeType, entry: true)) {
          issues.Add((true, $"{what}.CompoundShapes[{i}] is a {shape.CompoundShapes[i].ShapeType}; a compound shape cannot hold one."));
        }
      }
    }

    static void ShapeIssues3D(List<(bool, string)> issues, string what, Shape3DConfig shape) {
      if (shape == null || shape.ShapeType == Shape3DType.None) {
        issues.Add((false, $"{what} has no shape type."));
        return;
      }
      if (!PhysicsShapeFields.IsAllowed(shape.ShapeType, entry: false)) {
        issues.Add((true, $"{what} is a {shape.ShapeType}, which only statics can have."));
        return;
      }
      if (shape.ShapeType != Shape3DType.Compound || shape.CompoundShapes == null) {
        return;
      }
      for (var i = 0; i < shape.CompoundShapes.Length; ++i) {
        if (!PhysicsShapeFields.IsAllowed(shape.CompoundShapes[i].ShapeType, entry: true)) {
          issues.Add((true, $"{what}.CompoundShapes[{i}] is a {shape.CompoundShapes[i].ShapeType}; a compound shape of an entity cannot hold one."));
        }
      }
    }

    public override Godot.Collections.Array<GDictionary> _GetPropertyList() {
      var properties = new Godot.Collections.Array<GDictionary>();
      var dimension = Dimension;
      foreach (var (name, _, is3D) in Groups) {
        var value = Group(name);
        if (value == null && dimension != (is3D ? 3 : 2)) {
          continue;
        }
        properties.Add(Property(name, Variant.Type.Nil, PropertyHint.None, name + "/", PropertyUsageFlags.Group));
        properties.Add(Property(name + "/" + EnabledToken, Variant.Type.Bool, PropertyHint.GroupEnable, "", PropertyUsageFlags.Editor));
        if (value == null) {
          continue;
        }
        var start = properties.Count;
        AssetPropertyCodec.AppendProperties(value, name + "/", properties);
        for (var i = start; i < properties.Count; ++i) {
          Adjust(properties[i]);
        }
      }
      return properties;
    }

    public override Variant _Get(StringName property) {
      var name = property.ToString();
      var group = GroupOf(name);
      if (group == null) {
        return default;
      }
      if (name.Length == group.Length + 1 + EnabledToken.Length && name.EndsWith(EnabledToken, StringComparison.Ordinal)) {
        return Group(group) != null;
      }
      return AssetPropertyCodec.TryGet(_physics, name, out var value) ? value : default;
    }

    public override bool _Set(StringName property, Variant value) {
      var name = property.ToString();
      var group = GroupOf(name);
      if (group == null) {
        return false;
      }
      if (name.Length == group.Length + 1 + EnabledToken.Length && name.EndsWith(EnabledToken, StringComparison.Ordinal)) {
        SetEnabled(group, value.AsBool());
        return true;
      }
      var enables = Group(group) == null;
      switch (AssetPropertyCodec.TrySet(_physics, name, value, out var error)) {
        case AssetPropertyResult.Set:
          // A first value of a group enables it; the shown fields follow the shape type and the inertia mode.
          Changed(enables || name.EndsWith("/" + ShapeTypeField, StringComparison.Ordinal) || name.EndsWith("/" + InertiaModeField, StringComparison.Ordinal));
          break;
        case AssetPropertyResult.ListChanged:
          Changed(true);
          break;
        case AssetPropertyResult.Rejected:
          GD.PushError($"QuantumEntityPrototype '{Name}': {name}: {error}; the value is ignored.");
          break;
        default:
          GD.PushWarning($"QuantumEntityPrototype '{Name}': {name}: not a stored value; the value is ignored.");
          break;
      }
      return true;
    }

    void ISerializationListener.OnBeforeSerialize() {
      var state = new GDictionary();
      var properties = new Godot.Collections.Array<GDictionary>();
      AssetPropertyCodec.AppendProperties(_physics, "", properties);
      foreach (var property in properties) {
        var name = property["name"].AsString();
        if (AssetPropertyCodec.TryGet(_physics, name, out var value)) {
          state[name] = value;
        }
      }
      _reloadState = state;
    }

    void ISerializationListener.OnAfterDeserialize() {
      // The values are rebuilt from the saved state with the reloaded types.
      var state = _reloadState;
      _reloadState = null;
      _physics = new QuantumEntityPrototypePhysics();
      if (state != null) {
        foreach (var (name, value) in state) {
          AssetPropertyCodec.TrySet(_physics, name.AsString(), value, out _);
        }
      }
      NotifyPropertyListChanged();
    }

    /// <summary>Enables a group with the engine prototype's defaults (no null <c>[Serializable]</c> class field, DEC-090), or disables it.</summary>
    void SetEnabled(string group, bool enabled) {
      if ((Group(group) != null) == enabled) {
        return;
      }
      object value = null;
      if (enabled) {
        value = Activator.CreateInstance(Array.Find(Groups, g => g.Name == group).Type);
        AssetPropertyCodec.CreateMissingObjects(value);
      }
      typeof(QuantumEntityPrototypePhysics).GetField(group).SetValue(_physics, value);
      Changed(true);
    }

    /// <summary>After a change: the property list when it changed and, in the editor, the warnings and the parent's gizmos.</summary>
    void Changed(bool listChanged) {
      if (listChanged) {
        NotifyPropertyListChanged();
      }
      if (Engine.IsEditorHint() && IsInsideTree()) {
        UpdateConfigurationWarnings();
        (GetParent() as Node3D)?.UpdateGizmos();
      }
    }

    object Group(string name) {
      switch (name) {
        case nameof(QuantumEntityPrototypePhysics.PhysicsCollider2D): return _physics.PhysicsCollider2D;
        case nameof(QuantumEntityPrototypePhysics.PhysicsBody2D): return _physics.PhysicsBody2D;
        case nameof(QuantumEntityPrototypePhysics.PhysicsCallbacks2D): return _physics.PhysicsCallbacks2D;
        case nameof(QuantumEntityPrototypePhysics.PhysicsCollider3D): return _physics.PhysicsCollider3D;
        case nameof(QuantumEntityPrototypePhysics.PhysicsBody3D): return _physics.PhysicsBody3D;
        case nameof(QuantumEntityPrototypePhysics.PhysicsCallbacks3D): return _physics.PhysicsCallbacks3D;
        default: return null;
      }
    }

    /// <summary>The group <paramref name="name"/> is a property of (<c>PhysicsCollider3D/...</c>), or null.</summary>
    static string GroupOf(string name) {
      foreach (var (group, _, _) in Groups) {
        if (name.Length > group.Length && name[group.Length] == '/' && name.StartsWith(group, StringComparison.Ordinal)) {
          return group;
        }
      }
      return null;
    }

    /// <summary>
    /// Shows a codec property in the inspector only where Unity's editor shows it: shape fields by the shape type of
    /// their shape (<see cref="PhysicsShapeFields"/>), the explicit inertia and the parametric inertia shape by the
    /// inertia mode; a hidden property stays stored. A shape type lists only the types the shape can have, and
    /// <c>IsPersistent</c> is read-only, as in Unity.
    /// </summary>
    void Adjust(GDictionary property) {
      var name = property["name"].AsString();
      var segments = name.Split('/');
      var is3D = segments[0].EndsWith("3D", StringComparison.Ordinal);
      var shown = true;
      var owner = segments[0];
      for (var i = 1; i < segments.Length - 1 && shown; ++i) {
        var segment = segments[i];
        owner += "/" + segment;
        if (i == 1 && segment.StartsWith("ExplicitInertia", StringComparison.Ordinal)) {
          shown = InertiaMode(segments[0]) == PhysicsBodyInertiaMode.Explicit;
        }
        var shape = segment is nameof(PhysicsCollider3DPrototype.ShapeConfig) or nameof(PhysicsBody3DPrototype.ParametricInertiaShape);
        var entry = segments[i - 1] == nameof(Shape3DConfig.CompoundShapes) && int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out _);
        if (i == 1 && segment == nameof(PhysicsBody3DPrototype.ParametricInertiaShape)) {
          shown = InertiaMode(segments[0]) == PhysicsBodyInertiaMode.ParametricShape;
        }
        if (!shown || !(shape || entry)) {
          continue;
        }
        var field = segments[i + 1];
        AssetPropertyCodec.TryGet(_physics, owner + "/" + ShapeTypeField, out var type);
        shown = is3D ? PhysicsShapeFields.IsShown(field, (Shape3DType)type.AsInt32()) : PhysicsShapeFields.IsShown(field, (Shape2DType)type.AsInt32());
        if (shown && field == ShapeTypeField && i + 2 == segments.Length) {
          property["hint_string"] = AllowedShapeTypes(property["hint_string"].AsString(), is3D, entry);
        }
        if (shown && field == nameof(Shape3DConfig.IsPersistent)) {
          property["usage"] = (int)(PropertyUsageFlags.Default | PropertyUsageFlags.ReadOnly);
        }
      }
      if (segments.Length == 2 && segments[1] == nameof(PhysicsBody2DPrototype.ExplicitInertia)) {
        shown = InertiaMode(segments[0]) == PhysicsBodyInertiaMode.Explicit;
      }
      if (!shown) {
        property["usage"] = (int)PropertyUsageFlags.Storage;
      }
    }

    PhysicsBodyInertiaMode? InertiaMode(string group) {
      return Group(group) switch {
        PhysicsBody2DPrototype body => body.InertiaMode,
        PhysicsBody3DPrototype body => body.InertiaMode,
        _ => null,
      };
    }

    /// <summary>An enum hint string (<c>Name:Value,...</c>) without the shape types the shape cannot have.</summary>
    static string AllowedShapeTypes(string hint, bool is3D, bool entry) {
      return string.Join(",", hint.Split(',').Where(item => {
        var value = byte.Parse(item.AsSpan(item.LastIndexOf(':') + 1), NumberStyles.None, CultureInfo.InvariantCulture);
        return is3D ? PhysicsShapeFields.IsAllowed((Shape3DType)value, entry) : PhysicsShapeFields.IsAllowed((Shape2DType)value, entry);
      }));
    }

    static GDictionary Property(string name, Variant.Type type, PropertyHint hint, string hintString, PropertyUsageFlags usage) {
      return new GDictionary {
        { "name", name },
        { "type", (int)type },
        { "hint", (int)hint },
        { "hint_string", hintString },
        { "usage", (int)usage },
      };
    }
  }
}
