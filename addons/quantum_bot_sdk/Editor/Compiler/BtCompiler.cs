#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;

  /// <summary>
  /// Compiles a <see cref="BotDocumentKind.BT"/> document. The tree of a shared document is compiled again for every
  /// node that uses it, because each use has its own state. Nodes that the root does not reach are left out.
  /// </summary>
  sealed class BtCompiler : BotCompiler {
    /// <summary>One use of a document's tree.</summary>
    sealed class Tree {
      public BotScope Scope;

      /// <summary>The documents around this one, to find a tree that contains itself.</summary>
      public string[] Documents;
      public readonly HashSet<string> Reached = new();
      public readonly Dictionary<string, BTNode> Assets = new();
      public readonly Dictionary<string, Tree> Shared = new();
    }

    readonly Func<string, BotDocument> _findDocument;
    readonly List<Tree> _trees = new();

    /// <summary>What the parent of a node refers to: its first decorator, or the node itself.</summary>
    readonly Dictionary<(Tree, string), BTNode> _entries = new();

    int _nodeId;
    int _serviceId;
    int _dataIndex;

    public BtCompiler(BotDocument document, string name, Func<string, BotDocument> findDocument) : base(document, name) {
      _findDocument = findDocument;
    }

    protected override void CompileDocument() {
      var root = CreateMain<BTRoot>(DocumentName, Main.Document.RootGuid, "Root");
      Result.Root = root;
      root.Id = _nodeId++;

      AddTree(Main, Array.Empty<string>(), "");
      foreach (var tree in _trees) {
        CreateFunctions(tree.Scope);
        CreateNodes<BTComposite>(tree);
        CreateNodes<BTLeaf>(tree);
      }
      foreach (var tree in _trees) {
        foreach (var node in tree.Scope.Nodes) {
          if (tree.Assets.GetValueOrDefault(node.Id) is BTComposite composite) {
            composite.Children = Children(tree, node);
          }
        }
      }
      if (Entry(_trees[0]) is { } first) {
        root.Child = first;
      }
      root.NodesAmount = _nodeId;
      root.NodeDataAmount = _dataIndex;
      CreateVariables(_trees.Select(t => t.Scope).ToList());
    }

    Tree AddTree(BotScope scope, string[] around, string suffix) {
      scope.NextDataIndex = () => {
        var index = default(BTDataIndex);
        index.SetIndexCompilerOnly(_dataIndex++);
        return index;
      };
      var tree = new Tree { Scope = scope, Documents = around.Append(scope.Document.Id).ToArray() };
      _trees.Add(tree);
      var roots = scope.Nodes.OfType<RootNode>().ToList();
      if (roots.Count != 1) {
        scope.Error(null, roots.Count == 0 ? "the tree has no root" : "the tree has several roots");
      } else if (!scope.Targets(roots[0], BotSlots.Children).Any()) {
        scope.Error(roots[0], "the root has no child");
      } else {
        Reach(tree, roots[0]);
      }
      foreach (var node in scope.Nodes.OfType<SharedTreeNode>().Where(n => tree.Reached.Contains(n.Id))) {
        var document = node.Document.Length > 0 ? _findDocument(node.Document) : null;
        if (document == null) {
          scope.Error(node, "its document does not exist");
        } else if (document.Kind != BotDocumentKind.BT) {
          scope.Error(node, "its document is not a behaviour tree");
        } else if (tree.Documents.Contains(document.Id)) {
          scope.Error(node, "its document contains this tree again");
        } else {
          var inner = $"/{node.Id}{suffix}";
          tree.Shared.Add(node.Id, AddTree(new BotScope(document, inner, Result), tree.Documents, inner));
        }
      }
      return tree;
    }

    void Reach(Tree tree, BotNode node) {
      foreach (var child in tree.Scope.Targets(node, BotSlots.Children)) {
        if (!tree.Reached.Add(child.Id)) {
          tree.Scope.Error(child, "it has several parents");
        } else if (child is AssetNode { Asset: BTComposite }) {
          Reach(tree, child);
        } else if (child is AssetNode { Asset: null }) {
          tree.Scope.TryGetAsset<BTNode>(child, out _);
        } else if (child is not (SharedTreeNode or AssetNode { Asset: BTLeaf })) {
          tree.Scope.Error(child, "a child must be a composite, a leaf or a shared tree");
        }
      }
    }

    void CreateNodes<T>(Tree tree) where T : BTNode {
      var scope = tree.Scope;
      foreach (var node in scope.Nodes.Where(n => tree.Reached.Contains(n.Id))) {
        if ((node as AssetNode)?.Asset is not T source) {
          continue;
        }
        var asset = CreateNode(tree, node, source);

        // Each decorator holds the next one, and the last one the node itself.
        BTDecorator last = null;
        BTDecorator first = null;
        foreach (var item in scope.Chain(node, BotSlots.Decorators)) {
          if (scope.TryGetAsset<BTDecorator>(item, out var decoratorSource)) {
            var decorator = CreateNode(tree, item, decoratorSource);
            first ??= decorator;
            if (last != null) {
              last.Child = decorator;
            }
            last = decorator;
          }
        }
        if (last != null) {
          last.Child = asset;
        }
        var services = scope.Chain(node, BotSlots.Services).Select(n => CreateService(scope, n)).Where(s => s != null)
          .Select(s => (AssetRef<BTService>)s).ToArray();
        if (asset is BTComposite composite) {
          composite.Services = services;
          composite.TopmostDecorator = composite.IsDynamic && first != null ? first : default(AssetRef<BTNode>);
        } else if (asset is BTLeaf leaf) {
          leaf.Services = services;
        }
        _entries[(tree, node.Id)] = first != null ? first : asset;
      }
    }

    T CreateNode<T>(Tree tree, BotNode node, T source) where T : BTNode {
      var asset = (T)BotObjects.Copy(source);
      tree.Scope.SetFields(node, asset);
      asset.Id = _nodeId++;
      asset.Label = node.Name;
      tree.Assets[node.Id] = asset;
      return AddNodeAsset(tree.Scope, node, asset, source.GetType().Name);
    }

    BTService CreateService(BotScope scope, BotNode node) {
      if (!scope.TryGetAsset<BTService>(node, out var source)) {
        return null;
      }
      var service = (BTService)BotObjects.Copy(source);
      scope.SetFields(node, service);
      service.Id = _serviceId++;
      service.Label = node.Name;
      return AddNodeAsset(scope, node, service, source.GetType().Name);
    }

    /// <summary>The children of a node from left to right.</summary>
    AssetRef<BTNode>[] Children(Tree tree, BotNode node) {
      return tree.Scope.Targets(node, BotSlots.Children).OrderBy(n => n.X)
        .Select(n => n is SharedTreeNode ? (tree.Shared.TryGetValue(n.Id, out var shared) ? Entry(shared) : null) : _entries.GetValueOrDefault((tree, n.Id)))
        .Where(n => n != null).Select(n => (AssetRef<BTNode>)n).ToArray();
    }

    /// <summary>What the root of a tree refers to.</summary>
    BTNode Entry(Tree tree) {
      while (true) {
        var root = tree.Scope.Nodes.OfType<RootNode>().FirstOrDefault();
        var child = root == null ? null : tree.Scope.Targets(root, BotSlots.Children).FirstOrDefault();
        if (child is not SharedTreeNode) {
          return child == null ? null : _entries.GetValueOrDefault((tree, child.Id));
        }
        if (!tree.Shared.TryGetValue(child.Id, out tree)) {
          return null;
        }
      }
    }
  }
}
#endif
