#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;

  /// <summary>
  /// The order in which Unity's compiler goes through the nodes and variables of a document. It keeps them in an AVL tree
  /// by id and visits a parent first, then its right side, then its left side, so the order depends on the shape the tree
  /// gets while the file is read. It decides, for example, which of two transitions of the same priority comes first.
  /// </summary>
  static class UnityMapOrder {
    sealed class Branch {
      public string Key;
      public Branch Left;
      public Branch Right;
      public int Height = 1;
    }

    /// <summary>The ids of a file, in the order of the file, as Unity's compiler visits them.</summary>
    public static List<string> Of(IEnumerable<string> ids) {
      Branch root = null;
      foreach (var id in ids) {
        root = Add(root, id);
      }
      var result = new List<string>();
      Visit(root, result);
      return result;
    }

    static void Visit(Branch branch, List<string> result) {
      if (branch != null) {
        result.Add(branch.Key);
        Visit(branch.Right, result);
        Visit(branch.Left, result);
      }
    }

    static Branch Add(Branch branch, string key) {
      if (branch == null) {
        return new Branch { Key = key };
      }
      var order = string.CompareOrdinal(key, branch.Key);
      if (order < 0) {
        branch.Left = Add(branch.Left, key);
      } else if (order > 0) {
        branch.Right = Add(branch.Right, key);
      }
      Measure(branch);
      switch (Balance(branch)) {
        case > 1:
          if (Balance(branch.Left) < 0) {
            branch.Left = RotateLeft(branch.Left);
          }
          return RotateRight(branch);
        case < -1:
          if (Balance(branch.Right) > 0) {
            branch.Right = RotateRight(branch.Right);
          }
          return RotateLeft(branch);
        default:
          return branch;
      }
    }

    static int Balance(Branch branch) => (branch.Left?.Height ?? 0) - (branch.Right?.Height ?? 0);

    static void Measure(Branch branch) => branch.Height = Math.Max(branch.Left?.Height ?? 0, branch.Right?.Height ?? 0) + 1;

    static Branch RotateLeft(Branch branch) {
      var top = branch.Right;
      branch.Right = top.Left;
      top.Left = branch;
      Measure(branch);
      Measure(top);
      return top;
    }

    static Branch RotateRight(Branch branch) {
      var top = branch.Left;
      branch.Left = top.Right;
      top.Right = branch;
      Measure(branch);
      Measure(top);
      return top;
    }
  }
}
#endif
