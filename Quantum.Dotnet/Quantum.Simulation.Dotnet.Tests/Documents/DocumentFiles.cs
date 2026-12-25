namespace Quantum.Tests {
  using System;
  using System.IO;
  using Quantum.BotSDK.Editor;

  /// <summary>Reads the <c>.tres</c> of a document without Godot, as <c>BotDocumentAsset</c> does.</summary>
  public static class DocumentFiles {
    public static BotDocument Load(string file) {
      var root = AssetFiles.Parse(File.ReadAllText(Path.Combine(AssetFiles.ProjectFolder, file)));
      root.Children.Remove("script");
      var document = new BotDocument();
      Items(root, "Variables", (_, _) => new BotVariable(), document.Variables.Add);
      Items(root, "Links", (_, _) => new BotLink(), document.Links.Add);
      Items(root, "Notes", (_, _) => new BotNote(), document.Notes.Add);
      Items(root, "Nodes", CreateNode, document.Nodes.Add);
      AssetFiles.Fill(document, root);
      return document;
    }

    static void Items<T>(AssetFiles.Node root, string list, Func<string, AssetFiles.Node, T> create, Action<T> add) where T : BotItem {
      if (!root.Children.Remove(list, out var items)) {
        return;
      }
      foreach (var (id, values) in items.Children) {
        var item = create(id, values);
        item.Id = id;
        AssetFiles.Fill(item, values);
        add(item);
      }
    }

    static BotNode CreateNode(string id, AssetFiles.Node values) {
      values.Children.Remove("Kind", out var kind);
      var node = (BotNode)Activator.CreateInstance(typeof(BotNode).Assembly.GetType($"Quantum.BotSDK.Editor.{AssetFiles.Text(kind.Value)}Node", true));
      if (node is AssetNode asset && values.Children.Remove("Class", out var type)) {
        asset.Asset = AssetObject.Create(AssetFiles.FindType(AssetFiles.Text(type.Value)));
        if (values.Children.Remove("Fields", out var fields)) {
          AssetFiles.Fill(asset.Asset, fields);
        }
      }
      return node;
    }
  }
}
