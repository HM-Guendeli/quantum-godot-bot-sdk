#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using Godot;

  /// <summary>
  /// Shows a <see cref="FramePrinter"/> dump as tree items, the way Unity's inspector reads it
  /// (<c>QuantumEditorUtility.TraverseDump</c>): one line per item, <c>name: value</c> for a value and <c>name:</c> for a
  /// group, two spaces of indent per level. The items under a parent are updated in place: an item at the same position
  /// is reused (and keeps its fold state while its name stays), missing ones are created, extra ones freed, so a refresh
  /// of an unchanged structure creates nothing. Editor main thread.
  /// </summary>
  internal static class QuantumStateDump {
    /// <summary>The column of an item's name.</summary>
    public const int NameColumn = 0;

    /// <summary>The column of an item's value.</summary>
    public const int ValueColumn = 1;

    /// <summary>Makes the children of <paramref name="parent"/> show <paramref name="dump"/>.</summary>
    public static void Fill(Tree tree, TreeItem parent, string dump) {
      var parents = new List<TreeItem> { parent };
      var used = new List<int> { 0 };
      var lineStart = 0;
      while (lineStart < dump.Length) {
        var lineEnd = dump.IndexOf('\n', lineStart);
        if (lineEnd < 0) {
          lineEnd = dump.Length;
        }
        var line = dump.AsSpan(lineStart, lineEnd - lineStart).TrimEnd('\r');
        lineStart = lineEnd + 1;

        var indent = 0;
        while (indent < line.Length && line[indent] == ' ') {
          ++indent;
        }
        var separator = line.IndexOf(':');
        if (separator <= indent) {
          continue; // not a "name: value" line
        }
        // A line deeper than one below its parent (a malformed dump) is put directly below it.
        var depth = Math.Min(indent / 2, parents.Count - 1);
        while (parents.Count > depth + 1) {
          Close(parents, used);
        }

        var name = line.Slice(indent, separator - indent).ToString();
        var value = line.Slice(separator + 1).Trim().ToString();
        var item = Child(tree, parents[depth], used[depth]++, name);
        item.SetText(ValueColumn, value);
        if (value.Length == 0) {
          parents.Add(item);
          used.Add(0);
        } else {
          Trim(item, 0);
        }
      }
      while (parents.Count > 0) {
        Close(parents, used);
      }
    }

    /// <summary>Frees the children of <paramref name="item"/> from <paramref name="keep"/> on.</summary>
    public static void Trim(TreeItem item, int keep) {
      for (var count = item.GetChildCount(); count > keep; --count) {
        item.GetChild(count - 1).Free();
      }
    }

    /// <summary>
    /// The child of <paramref name="parent"/> at <paramref name="index"/>, named <paramref name="name"/>: created when
    /// missing; a reused child keeps its fold state while its name stays, and is unfolded when the name changed.
    /// </summary>
    static TreeItem Child(Tree tree, TreeItem parent, int index, string name) {
      TreeItem item;
      if (index < parent.GetChildCount()) {
        item = parent.GetChild(index);
        if (item.GetText(NameColumn) == name) {
          return item;
        }
        item.Collapsed = false;
      } else {
        item = tree.CreateItem(parent);
      }
      item.SetText(NameColumn, name);
      return item;
    }

    static void Close(List<TreeItem> parents, List<int> used) {
      var last = parents.Count - 1;
      Trim(parents[last], used[last]);
      parents.RemoveAt(last);
      used.RemoveAt(last);
    }
  }
}
#endif
