#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.IO;
  using System.Linq;
  using System.Text.RegularExpressions;
  using Godot;
  using Quantum.Editor;
  using GDictionary = Godot.Collections.Dictionary;

  /// <summary>
  /// The documents of the project and the asset files compiled from them. Each compiled file carries its document's id as
  /// metadata, so a renamed or changed document removes the files it no longer needs, and no others.
  /// </summary>
  public static class BotDocumentFiles {
    /// <summary>The project setting with the folder that compiled assets go to.</summary>
    public const string OutputFolderSetting = "quantum_bot_sdk/compiler/output_folder";
    public const string DefaultOutputFolder = "res://QuantumUser/Resources/DB/CircuitExport";

    const string OwnerMetadata = "bot_document";

    static string OutputFolder => ProjectSettings.GetSetting(OutputFolderSetting, DefaultOutputFolder).AsString().TrimEnd('/');

    /// <summary>The documents of the project.</summary>
    public static List<string> List() {
      return TresFiles("res://").Where(f => FirstLine(f).Contains($"script_class=\"{nameof(BotDocumentAsset)}\"", StringComparison.Ordinal)).ToList();
    }

    /// <summary>
    /// Compiles a document and writes its assets. Prints the messages, and adds them to <paramref name="messages"/>. False
    /// when there was an error.
    /// </summary>
    public static bool Compile(string path, List<BotCompilerMessage> messages = null) {
      if (ResourceLoader.Load(path) is not BotDocumentAsset resource) {
        GD.PushError($"Bot SDK: {path} is not an AI document.");
        return false;
      }
      var result = BotCompiler.Compile(resource.Document, path.GetFile().GetBaseName(), id => Find(id, resource));
      messages?.AddRange(result.Messages);
      foreach (var message in result.Messages) {
        var text = $"Bot SDK: {path}: {message.Text}{(message.NodeId.Length > 0 ? $" (node {message.NodeId})" : "")}";
        if (message.IsError) {
          GD.PushError(text);
        } else {
          GD.PushWarning(text);
        }
      }
      if (!result.Success) {
        return false;
      }
      try {
        var (written, removed) = Write(resource.Document, result);
        GD.Print($"Bot SDK: {path} compiled: {written} assets{(removed > 0 ? $", {removed} old files removed" : "")}.");
      } catch (IOException e) {
        GD.PushError($"Bot SDK: {path}: {e.Message}");
        messages?.Add(new BotCompilerMessage(true, e.Message, resource.Document.Id, ""));
        return false;
      }
      Notify(path.GetFile().GetBaseName(), result);
      return true;
    }

    /// <summary>Writes a new document: an HFSM with one state, a behaviour tree with only its root, or one consideration. False when that failed.</summary>
    public static bool Create(string path, BotDocumentKind kind) {
      var asset = new BotDocumentAsset { Document = new BotDocument { Kind = kind } };
      BotNode first = kind switch {
        BotDocumentKind.BT => new RootNode { Name = "Root" },
        BotDocumentKind.UT => new ConsiderationNode { Name = "NewConsideration" },
        _ => new StateNode { Name = "NewState" },
      };
      BotEdits.Add(asset.Document, first, BotGraphs.Root, 0, 0);
      asset.TakeOverPath(path);
      var error = ResourceSaver.Save(asset, path);
      if (error != Error.Ok) {
        GD.PushError($"Bot SDK: {path} was not written: {error}.");
        return false;
      }
      EditorInterface.Singleton.GetResourceFilesystem().UpdateFile(path);
      return true;
    }

    /// <summary>Imports a document of the Unity Bot SDK (<c>.xml</c>) to a file in <paramref name="folder"/>. Null after an error.</summary>
    public static string Import(string xml, string folder) {
      var path = $"{folder.TrimEnd('/')}/{Path.GetFileNameWithoutExtension(xml)}.tres";
      if (Godot.FileAccess.FileExists(path)) {
        GD.PushError($"Bot SDK: {path} exists already; delete it to import the document again.");
        return null;
      }
      UnityDocumentImporter.Result import;
      try {
        import = UnityDocumentImporter.Import(xml);
      } catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) {
        GD.PushError($"Bot SDK: {e.Message}");
        return null;
      }
      foreach (var warning in import.Warnings) {
        GD.PushWarning($"Bot SDK: {xml}: {warning}");
      }
      DirAccess.MakeDirRecursiveAbsolute(folder);
      var error = ResourceSaver.Save(new BotDocumentAsset { Document = import.Document }, path);
      if (error != Error.Ok) {
        GD.PushError($"Bot SDK: {path} was not written: {error}.");
        return null;
      }
      GD.Print($"Bot SDK: {xml} imported to {path}: {import.Document.Nodes.Count} nodes, {import.Warnings.Count} warnings.");
      return path;
    }

    /// <summary>
    /// Tells the editor about written and removed files, and brings Quantum's asset index up to date, which the game finds
    /// its assets with. Call it once after importing or compiling.
    /// </summary>
    public static bool Refresh() {
      EditorInterface.Singleton.GetResourceFilesystem().Scan();
      return QuantumEditorPlugin.RebuildAssetIndex("res://", TresFiles("res://").ToList(), reportSummary: false);
    }

    static BotDocument Find(string id, BotDocumentAsset compiled) => compiled.Document.Id == id ? compiled.Document : FindAsset(id)?.Document;

    /// <summary>The document with an id, or null.</summary>
    public static BotDocumentAsset FindAsset(string id) => List().Select(f => ResourceLoader.Load(f) as BotDocumentAsset).FirstOrDefault(d => d?.Document.Id == id);

    /// <summary>The file of the document that a compiled asset was made from, or null.</summary>
    /// <param name="assetPath">Quantum's path of the asset: without res:// and extension.</param>
    public static string DocumentOf(string assetPath) {
      var compiled = $"res://{assetPath}.tres";
      if (!Godot.FileAccess.FileExists(compiled)) {
        return null;
      }
      var id = Regex.Match(Godot.FileAccess.GetFileAsString(compiled), $"^metadata/{OwnerMetadata} = \"([^\"]+)\"", RegexOptions.Multiline);
      return id.Success ? FindAsset(id.Groups[1].Value)?.ResourcePath : null;
    }

    /// <summary>The Quantum asset with a GUID, from its file, or null.</summary>
    public static QuantumAsset LoadAsset(long guid) {
      var line = $"\nGuid = {guid}\n";
      return guid == 0 ? null : TresFiles("res://").Where(f => Godot.FileAccess.GetFileAsString(f).Contains(line, StringComparison.Ordinal))
        .Select(f => ResourceLoader.Load(f)).OfType<QuantumAsset>().FirstOrDefault();
    }

    static (int Written, int Removed) Write(BotDocument document, BotCompilerResult result) {
      var folder = OutputFolder;
      var files = result.Assets.ToDictionary(a => PathOf(folder, a, result), a => a.Asset);

      // Files of this document, and files in the folder that hold one of its assets, such as converted ones of Unity.
      var guids = result.Assets.Select(a => a.Asset.Guid.Value).ToHashSet();
      var old = new HashSet<string>();
      foreach (var file in TresFiles(folder)) {
        var text = Godot.FileAccess.GetFileAsString(file);
        var guid = Regex.Match(text, @"^Guid = (\d+)$", RegexOptions.Multiline);
        if (text.Contains($"metadata/{OwnerMetadata} = \"{document.Id}\"", StringComparison.Ordinal)
          || (guid.Success && long.TryParse(guid.Groups[1].Value, out var value) && guids.Contains(value))) {
          old.Add(file);
        } else if (files.ContainsKey(file)) {
          throw new IOException($"{file} belongs to something else; rename the document or remove that file. Nothing was written");
        }
      }

      foreach (var (path, asset) in files) {
        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
        var resource = new QuantumAsset { Guid = asset.Guid.Value, AssetType = asset.GetType().FullName };
        var properties = new Godot.Collections.Array<GDictionary>();
        AssetPropertyCodec.AppendProperties(asset, "", properties);
        foreach (var name in properties.Select(p => p["name"].AsString())) {
          if (AssetPropertyCodec.TryGet(asset, name, out var value)) {
            resource.Set(name, value);
          }
        }
        resource.SetMeta(OwnerMetadata, document.Id);
        // An asset that is open in the editor shows the new values.
        resource.TakeOverPath(path);
        var error = ResourceSaver.Save(resource, path);
        if (error != Error.Ok) {
          throw new IOException($"{path} was not written: {error}");
        }
      }

      old.ExceptWith(files.Keys);
      foreach (var file in old) {
        DirAccess.RemoveAbsolute(file);
        // Fails, as it should, while the folder has other files.
        if (DirAccess.GetFilesAt(file.GetBaseDir()).Length == 0) {
          DirAccess.RemoveAbsolute(file.GetBaseDir());
        }
      }
      return (files.Count, old.Count);
    }

    static string PathOf(string folder, BotCompiledAsset asset, BotCompilerResult result) {
      var type = asset.Asset switch {
        AIBlackboard or AIBlackboardInitializer => "Blackboard",
        AIConfig => "AIConfig",
        _ => result.Root switch {
          HFSMRoot => "HFSM",
          BTRoot => "BT",
          _ => "UT",
        },
      };
      return asset.IsMain ? $"{folder}/{type}_Assets/{asset.Name}.tres"
        : $"{folder}/{type}_Assets/{result.Assets.First(a => a.Asset == result.Root).Name}/{asset.Name}.tres";
    }

    static void Notify(string name, BotCompilerResult result) {
      AssetRef<AIBlackboard> blackboard = result.Blackboard;
      AssetRef<AIBlackboardInitializer> initializer = result.BlackboardInitializer;
      AssetRef<AIConfig> config = result.Config;
      switch (result.Root) {
        case HFSMRoot root:
          BotSDKCompilerCallbacks.HFSMCompiled?.Invoke(name, root, blackboard, initializer, config);
          break;
        case BTRoot root:
          BotSDKCompilerCallbacks.BTCompiled?.Invoke(name, root, blackboard, initializer, config);
          break;
        case UTRoot root:
          BotSDKCompilerCallbacks.UTCompiled?.Invoke(name, root, blackboard, initializer, config);
          break;
      }
    }

    static IEnumerable<string> TresFiles(string folder) {
      if (!DirAccess.DirExistsAbsolute(folder) || (folder != "res://" && Godot.FileAccess.FileExists($"{folder}/.gdignore"))) {
        return Array.Empty<string>();
      }
      var prefix = folder.EndsWith('/') ? folder : folder + "/";
      return DirAccess.GetFilesAt(folder).Where(f => f.EndsWith(".tres", StringComparison.Ordinal)).Select(f => prefix + f)
        .Concat(DirAccess.GetDirectoriesAt(folder).Where(d => !d.StartsWith('.')).SelectMany(d => TresFiles(prefix + d)));
    }

    static string FirstLine(string path) {
      using var file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read);
      return file?.GetLine() ?? "";
    }
  }
}
#endif
