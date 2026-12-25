#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using Godot;
  using Photon.Deterministic;
  using Quantum.Prototypes;

  /// <summary>
  /// Bakes the entities a scene describes (AB "Baking map entities and entity prototype scenes", DEC-056, R006 F3/F5): each
  /// <see cref="QuantumEntityPrototype"/> node becomes one <c>ComponentPrototypeSet</c>. A level's prototype nodes become
  /// <c>Map.MapEntities</c>; an entity prototype scene's root and nested members become an <c>EntityPrototype</c>'s <c>Container</c> and
  /// <c>Nested</c>, as Unity's <c>BakePrototypes</c> and prototype importer build them.
  /// <para>
  /// An entity's components are copies of its list's, made by <see cref="QuantumComponentList.CreatePrototypes"/> for the
  /// owning node (DEC-115), plus the implicit ones: a <c>Transform3D</c> or <c>Transform2D</c> from the entity node's
  /// global transform (<see cref="GodotSpace"/>, the bake's pixels per unit, rotations in degrees), the physics
  /// components the node enables for its dimension (<see cref="QuantumEntityPrototype.PhysicsCollider3D"/> and the
  /// others, as Unity's <c>SerializeImplicitComponents</c>: the collider with its shape scaled by the entity node's
  /// global scale, <see cref="PhysicsShapeScaling"/>; its callbacks; its body when the collider is no trigger, with the
  /// parametric inertia shape scaled) and, on a root prototype node alone, a <c>View</c> with the GUID of the root's
  /// <see cref="QuantumEntityView"/> (the self-view). Map entities and nested members get no <c>View</c>: as in Unity,
  /// their views bind by index through the map entity views and the root's view entry. Each entity reference path
  /// resolves relative to its owning node to the index of the entity it reaches in the bake context (the map entities,
  /// or the entity prototype scene's root and nested members), so one shared list resolves per owner.
  /// </para>
  /// <para>
  /// Errors name the scene and the node, are added to the caller's list, and mean the outputs are not to be used;
  /// warnings (physics settings the bake leaves out, <see cref="QuantumEntityPrototype.PhysicsIssues"/>) go to the
  /// caller's warnings. The scene is read outside the tree, so none of its scripts runs. Editor main thread.
  /// </para>
  /// </summary>
  internal static class PrototypeBaker {
    /// <summary>
    /// The root prototype node of the scene <paramref name="sceneRoot"/>: its first child that is a
    /// <see cref="QuantumEntityPrototype"/>, or null when the scene is no entity prototype scene.
    /// </summary>
    public static QuantumEntityPrototype RootPrototype(Node sceneRoot) {
      for (int i = 0, count = sceneRoot.GetChildCount(); i < count; ++i) {
        if (sceneRoot.GetChild(i) is QuantumEntityPrototype prototype) {
          return prototype;
        }
      }
      return null;
    }

    /// <summary>The distinct component lists of the prototype nodes below <paramref name="sceneRoot"/>, which the bake disposes once the scene is freed.</summary>
    public static List<QuantumComponentList> ComponentLists(Node sceneRoot) {
      var lists = new HashSet<QuantumComponentList>();
      var pending = new Stack<Node>();
      pending.Push(sceneRoot);
      while (pending.Count > 0) {
        var node = pending.Pop();
        if (node is QuantumEntityPrototype { Components: { } list }) {
          lists.Add(list);
        }
        for (var i = node.GetChildCount() - 1; i >= 0; --i) {
          pending.Push(node.GetChild(i));
        }
      }
      return lists.ToList();
    }

    /// <summary>
    /// Bakes every prototype node below <paramref name="sceneRoot"/> (the scene's own and those of instanced scenes, in
    /// tree order) into <paramref name="map"/>'s <c>MapEntities</c>, and adds each one's view path relative to
    /// <paramref name="mapNode"/> (empty when it has none) to <paramref name="views"/>.
    /// </summary>
    public static void BakeMapEntities(string scenePath, Node sceneRoot, QuantumMap mapNode, FP pixelsPerUnit, Map map, List<string> views,
      List<string> errors, List<string> warnings) {
      Frame.InitStatic();
      var entities = Collect(scenePath, sceneRoot, errors);
      var indices = Indices(entities);
      map.MapEntities = new ComponentPrototypeSet[entities.Count];
      for (var i = 0; i < entities.Count; ++i) {
        var components = Build(scenePath, sceneRoot, entities[i], indices, pixelsPerUnit, default, errors, warnings);
        if (components != null) {
          map.MapEntities[i] = ComponentPrototypeSet.FromArray(components);
        }
        var view = EntityView(scenePath, sceneRoot, entities[i], errors);
        views.Add(view == null ? "" : PathOf(mapNode, view));
      }
    }

    /// <summary>
    /// Bakes the entity prototype scene whose root prototype node is <paramref name="root"/> (a child of <paramref name="sceneRoot"/>) into
    /// <paramref name="prototype"/>: the root is the <c>Container</c>, with the self-view when the root has a view; every
    /// other prototype node below the scene root, in tree order, is one of <c>Nested</c>. Adds each nested member's view
    /// path relative to the scene root (empty when it has none) to <paramref name="nestedViews"/>. A nested member's view
    /// without a root view is a warning added to <paramref name="warnings"/>, as in Unity: the scene stays valid as a
    /// level's building block, where each instanced member is a map entity with its own view, but an entity created at
    /// runtime binds its nested views through the root's view, so these never bind there.
    /// </summary>
    public static void BakeEntityPrototype(string scenePath, Node sceneRoot, QuantumEntityPrototype root, FP pixelsPerUnit, EntityPrototype prototype,
      List<string> nestedViews, List<string> errors, List<string> warnings) {
      Frame.InitStatic();
      var entities = Collect(scenePath, sceneRoot, errors);
      entities.Remove(root);
      entities.Insert(0, root);
      var indices = Indices(entities);

      // Two root views are the root view's error (QuantumSceneBaker), not reported again here.
      var rootView = EntityView(scenePath, sceneRoot, root, null);
      var selfView = rootView == null ? default : new AssetGuid(rootView.Get(QuantumEntityView.PropertyName.ViewGuid).AsInt64());
      var container = Build(scenePath, sceneRoot, root, indices, pixelsPerUnit, selfView, errors, warnings);
      if (container != null) {
        prototype.Container = ComponentPrototypeSet.FromArray(container);
      }
      prototype.Nested = new ComponentPrototypeSet[entities.Count - 1];
      for (var i = 1; i < entities.Count; ++i) {
        var components = Build(scenePath, sceneRoot, entities[i], indices, pixelsPerUnit, default, errors, warnings);
        if (components != null) {
          prototype.Nested[i - 1] = ComponentPrototypeSet.FromArray(components);
        }
        var view = EntityView(scenePath, sceneRoot, entities[i], errors);
        if (view != null && rootView == null) {
          warnings.Add($"{scenePath}: the QuantumEntityView '{PathOf(sceneRoot, view)}' of the nested member '{PathOf(sceneRoot, entities[i])}' does "
            + $"not bind when the scene's entity is created at runtime, because the root prototype node '{PathOf(sceneRoot, root)}' has no QuantumEntityView: "
            + "nested views bind through the root's view. It binds only where the scene is instanced in a level. Give the root a QuantumEntityView if "
            + "the scene's entity is created at runtime.");
        }
        nestedViews.Add(view == null ? "" : PathOf(sceneRoot, view));
      }
    }

    /// <summary>
    /// Every prototype node below <paramref name="sceneRoot"/>, in tree order. Two prototype nodes under one parent are
    /// an error naming the parent and both.
    /// </summary>
    static List<QuantumEntityPrototype> Collect(string scenePath, Node sceneRoot, List<string> errors) {
      var entities = new List<QuantumEntityPrototype>();
      var pending = new Stack<Node>();
      pending.Push(sceneRoot);
      while (pending.Count > 0) {
        var node = pending.Pop();
        QuantumEntityPrototype first = null;
        for (int i = 0, count = node.GetChildCount(); i < count; ++i) {
          if (node.GetChild(i) is not QuantumEntityPrototype prototype) {
            continue;
          }
          if (first == null) {
            first = prototype;
          } else {
            errors.Add($"{scenePath}: the node '{PathOf(sceneRoot, node)}' has two QuantumEntityPrototype children, '{first.Name}' and '{prototype.Name}'; "
              + "an entity node has one. The scene is not baked.");
          }
        }
        for (var i = node.GetChildCount() - 1; i >= 0; --i) {
          pending.Push(node.GetChild(i));
        }
        if (node is QuantumEntityPrototype entity && node != sceneRoot) {
          entities.Add(entity);
        }
      }
      return entities;
    }

    static Dictionary<QuantumEntityPrototype, int> Indices(List<QuantumEntityPrototype> entities) {
      var indices = new Dictionary<QuantumEntityPrototype, int>(entities.Count);
      for (var i = 0; i < entities.Count; ++i) {
        indices.Add(entities[i], i);
      }
      return indices;
    }

    /// <summary>
    /// The components of the entity of <paramref name="node"/>, or null when it has errors: its list's copies with the
    /// references resolved in <paramref name="indices"/>, the implicit transform, the node's physics components and,
    /// when valid, the <paramref name="selfView"/>.
    /// </summary>
    static ComponentPrototype[] Build(string scenePath, Node sceneRoot, QuantumEntityPrototype node, Dictionary<QuantumEntityPrototype, int> indices,
      FP pixelsPerUnit, AssetGuid selfView, List<string> errors, List<string> warnings) {
      var errorCount = errors.Count;
      var owner = PathOf(sceneRoot, node);
      foreach (var (error, message) in node.PhysicsIssues()) {
        if (error) {
          errors.Add($"{scenePath}: the QuantumEntityPrototype '{owner}': {message} The scene is not baked.");
        } else {
          warnings.Add($"{scenePath}: the QuantumEntityPrototype '{owner}': {message}");
        }
      }
      var components = new List<ComponentPrototype>();
      var physics = new List<ComponentPrototype>();
      var list = node.Components;
      if (list != null) {
        var kept = list.KeptProperties;
        if (kept.Length > 0) {
          errors.Add($"{scenePath}: the component list{ListName(list)} of the QuantumEntityPrototype '{owner}' keeps values the codec does not accept "
            + $"({string.Join(", ", kept)}), which a bake would lose. Fix the component type or the value, or remove it. The scene is not baked.");
          return null;
        }
        ComponentPrototype[] copies;
        try {
          copies = list.CreatePrototypes((path, place) => Resolve(scenePath, sceneRoot, node, path, place, indices, errors));
        } catch (ArgumentException e) {
          errors.Add($"{scenePath}: the component list{ListName(list)} of the QuantumEntityPrototype '{owner}' has a dictionary whose keys reach the "
            + $"same entity ({e.Message}). The scene is not baked.");
          return null;
        }
        foreach (var copy in copies) {
          if (copy != null && QuantumComponentList.IsNodeComponent(copy.GetType())) {
            errors.Add($"{scenePath}: the component list{ListName(list)} of the QuantumEntityPrototype '{owner}' has a {copy.GetType().Name}, which the "
              + "list does not offer: the baker adds the transform and the view from the scene (the entity node's transform, the root's "
              + "QuantumEntityView), and the physics components are the QuantumEntityPrototype's physics groups. Remove it from the list. "
              + "The scene is not baked.");
          } else if (copy != null) {
            components.Add(copy);
          }
        }
      }

      switch (node.Transform ? node.GetParent() : null) {
        case Node3D node3D: {
          var transform = SceneTransforms.GlobalTransform(node3D);
          components.Add(new Transform3DPrototype {
            Position = GodotSpace.ToQuantum(transform.Origin),
            Rotation = GodotSpace.ToQuantum(transform.Basis.GetRotationQuaternion()).AsEuler,
          });
          AddPhysics3D(node, RoundedScale(transform.Basis.Scale), physics);
          break;
        }
        case Node2D node2D: {
          var transform = SceneTransforms.GlobalTransform(node2D);
          components.Add(new Transform2DPrototype {
            Position = GodotSpace.ToQuantum2D(transform.Origin, pixelsPerUnit),
            Rotation = GodotSpace.ToQuantumAngle2D(transform.Rotation) * FP.Rad2Deg,
          });
          AddPhysics2D(node, RoundedScale(transform.Scale), physics);
          break;
        }
      }
      if (selfView.IsValid) {
        components.Add(new ViewPrototype { Current = new AssetRef<EntityView>(selfView) });
      }

      foreach (var duplicate in components.GroupBy(c => c.GetType()).Where(g => g.Count() > 1)) {
        errors.Add($"{scenePath}: the component list{ListName(list)} of the QuantumEntityPrototype '{owner}' has {duplicate.Count()} {duplicate.Key.Name}s; "
          + "an entity has one component of each type. The scene is not baked.");
      }
      components.AddRange(physics);
      return errors.Count == errorCount ? components.ToArray() : null;
    }

    /// <summary>
    /// Adds the node's 3D physics components: the collider with its shape scaled by <paramref name="scale"/>, its
    /// callbacks, and its body when the collider is no trigger, with the parametric inertia shape scaled.
    /// </summary>
    static void AddPhysics3D(QuantumEntityPrototype node, FPVector3 scale, List<ComponentPrototype> components) {
      if (node.PhysicsCollider3D is not { } collider) {
        return;
      }
      var colliderCopy = Copy(collider);
      colliderCopy.ShapeConfig = PhysicsShapeScaling.Scale(collider.ShapeConfig, scale);
      components.Add(colliderCopy);
      if (node.PhysicsCallbacks3D is { } callbacks) {
        components.Add(Copy(callbacks));
      }
      if (!collider.IsTrigger && node.PhysicsBody3D is { } body) {
        var bodyCopy = Copy(body);
        bodyCopy.ParametricInertiaShape = PhysicsShapeScaling.Scale(body.ParametricInertiaShape, scale);
        components.Add(bodyCopy);
      }
    }

    /// <summary>The 2D counterpart of <see cref="AddPhysics3D"/>.</summary>
    static void AddPhysics2D(QuantumEntityPrototype node, FPVector2 scale, List<ComponentPrototype> components) {
      if (node.PhysicsCollider2D is not { } collider) {
        return;
      }
      var colliderCopy = Copy(collider);
      colliderCopy.ShapeConfig = PhysicsShapeScaling.Scale(collider.ShapeConfig, scale);
      components.Add(colliderCopy);
      if (node.PhysicsCallbacks2D is { } callbacks) {
        components.Add(Copy(callbacks));
      }
      if (!collider.IsTrigger && node.PhysicsBody2D is { } body) {
        var bodyCopy = Copy(body);
        bodyCopy.ParametricInertiaShape = PhysicsShapeScaling.Scale(body.ParametricInertiaShape, scale);
        components.Add(bodyCopy);
      }
    }

    /// <summary>A deep copy of one of the node's physics prototypes, as after a save and a load (they hold no entity reference).</summary>
    static T Copy<T>(T prototype) where T : ComponentPrototype {
      return (T)AssetPropertyCodec.Copy(prototype, "", (id, _) => id);
    }

    /// <summary>A global scale as the nearest FPs, Unity's <c>ToRoundedFPVector3</c>: a scale of one stays exactly one.</summary>
    internal static FPVector3 RoundedScale(Vector3 scale) {
      return new FPVector3(FP.FromRoundedFloat_UNSAFE(scale.X), FP.FromRoundedFloat_UNSAFE(scale.Y), FP.FromRoundedFloat_UNSAFE(scale.Z));
    }

    /// <summary>The 2D counterpart of <see cref="RoundedScale(Vector3)"/>.</summary>
    internal static FPVector2 RoundedScale(Vector2 scale) {
      return new FPVector2(FP.FromRoundedFloat_UNSAFE(scale.X), FP.FromRoundedFloat_UNSAFE(scale.Y));
    }

    /// <summary>
    /// The map entity id of the entity that <paramref name="path"/>, relative to <paramref name="owner"/>, reaches: a
    /// prototype node or a node with one, listed in <paramref name="indices"/>. Anything else is an error naming the
    /// owner and the target, and gives <see cref="MapEntityId.Invalid"/>.
    /// </summary>
    static MapEntityId Resolve(string scenePath, Node sceneRoot, QuantumEntityPrototype owner, string path, string place,
      Dictionary<QuantumEntityPrototype, int> indices, List<string> errors) {
      Node target = null;
      using (var nodePath = new NodePath(path)) {
        // An absolute path reaches no node of a scene read outside the tree (and Godot would log an error for it).
        if (!nodePath.IsAbsolute()) {
          target = owner.GetNodeOrNull(nodePath);
        }
      }
      if (target == null) {
        errors.Add($"{scenePath}: the QuantumEntityPrototype '{PathOf(sceneRoot, owner)}' references '{path}' ({place}), which reaches no node of the scene. "
          + "Point it at an entity node or its QuantumEntityPrototype. The scene is not baked.");
        return MapEntityId.Invalid;
      }
      var prototype = target as QuantumEntityPrototype;
      for (int i = 0, count = target.GetChildCount(); prototype == null && i < count; ++i) {
        prototype = target.GetChild(i) as QuantumEntityPrototype;
      }
      if (prototype != null && indices.TryGetValue(prototype, out var index)) {
        return MapEntityId.Create(index);
      }
      errors.Add($"{scenePath}: the QuantumEntityPrototype '{PathOf(sceneRoot, owner)}' references '{path}' ({place}), which reaches "
        + $"'{PathOf(sceneRoot, target)}', no entity of the scene: neither a QuantumEntityPrototype nor a node with one. The scene is not baked.");
      return MapEntityId.Invalid;
    }

    /// <summary>
    /// The view of the entity of <paramref name="prototype"/>: the one <see cref="QuantumEntityView"/> among its parent
    /// and its siblings, or null. Two are an error when <paramref name="errors"/> is given; the first is returned.
    /// </summary>
    static Node EntityView(string scenePath, Node sceneRoot, QuantumEntityPrototype prototype, List<string> errors) {
      var parent = prototype.GetParent();
      Node view = QuantumSceneBaker.IsView(parent) ? parent : null;
      for (int i = 0, count = parent.GetChildCount(); i < count; ++i) {
        var sibling = parent.GetChild(i);
        if (!QuantumSceneBaker.IsView(sibling)) {
          continue;
        }
        if (view == null) {
          view = sibling;
        } else {
          errors?.Add($"{scenePath}: the entity '{PathOf(sceneRoot, parent)}' has two QuantumEntityViews, '{PathOf(sceneRoot, view)}' and "
            + $"'{PathOf(sceneRoot, sibling)}'; an entity has one view. The scene is not baked.");
          break;
        }
      }
      return view;
    }

    /// <summary>The list's file in parentheses with a leading space, or nothing for a list embedded in a scene.</summary>
    static string ListName(QuantumComponentList list) {
      var path = list?.ResourcePath ?? "";
      return path.Length == 0 || path.Contains("::", StringComparison.Ordinal) ? "" : $" ({path})";
    }

    static string PathOf(Node from, Node node) {
      using var path = from.GetPathTo(node);
      return path.ToString();
    }
  }
}
#endif
