#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.IO;
  using System.Linq;
  using System.Text;
  using System.Text.RegularExpressions;
  using Godot;
  using Photon.Deterministic;

  /// <summary>
  /// "Create New → Quantum Script" in the FileSystem dock's context menu: Unity's "Create → Quantum" script items
  /// (<see cref="QuantumScriptTemplates"/>). An item asks for a name and writes <c>&lt;Name&gt;.cs</c> (or <c>.qtn</c>)
  /// from its template into the folder, never over an existing file, selects it in the dock and opens a script in the
  /// script editor. Gameplay items are enabled only inside <see cref="SimulationFolder"/> (the gameplay project
  /// compiles nothing else) and outside the code generator's folder; Godot scripts only outside
  /// <see cref="QuantumUserFolder"/>, which the game assembly does not compile. Added and removed by
  /// <see cref="QuantumEditorPlugin"/>. Editor main thread.
  /// </summary>
  [Tool]
  public partial class QuantumScriptCreateMenu : EditorContextMenuPlugin {
    /// <summary>The submenu's name in "Create New".</summary>
    internal const string MenuName = "Quantum Script";

    /// <summary>The folder of the gameplay code.</summary>
    internal const string SimulationFolder = "res://" + QtnCodeGen.QtnFolder + "/Simulation/";

    /// <summary>The folder the game assembly leaves out.</summary>
    internal const string QuantumUserFolder = "res://" + QtnCodeGen.QtnFolder + "/";

    const string GeneratedFolder = "res://" + QtnCodeGen.OutputFolder + "/";

    /// <summary>An ASCII C# identifier that starts with a letter; also a portable file name.</summary>
    static readonly Regex NamePattern = new("^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.CultureInvariant);

    /// <summary>Namespaces in which a type of the new name would clash with, or be hidden by, the new class.</summary>
    static readonly string[] ClashNamespaces = { "Quantum", "Photon.Deterministic", "Godot" };

    public override void _PopupMenu(string[] paths) {
      // Godot frees the submenu on every popup, with its signal connections, so a new one is made each time.
      AddContextSubmenuItem(MenuName, BuildMenu(paths.Length > 0 ? paths[0] : "res://"));
    }

    /// <summary>
    /// The "Quantum Script" menu for <paramref name="folder"/>: one item per template, its id the template's position in
    /// <see cref="QuantumScriptTemplates.All"/>, a separator before the Godot scripts. An item that may not go into the
    /// folder is disabled and its tooltip says where it goes.
    /// </summary>
    internal static PopupMenu BuildMenu(string folder) {
      var templates = QuantumScriptTemplates.All;
      var menu = new PopupMenu();
      for (var i = 0; i < templates.Count; ++i) {
        var template = templates[i];
        if (i > 0 && templates[i - 1].IsSimulation && !template.IsSimulation) {
          menu.AddSeparator();
        }
        menu.AddItem(template.Label, i);
        var item = menu.ItemCount - 1;
        var folderError = FolderError(folder, template);
        menu.SetItemDisabled(item, folderError != null);
        menu.SetItemTooltip(item, folderError ?? template.Description);
      }
      // A menu Godot frees with its connections: a C# event is fine here (DEC-082 is about connections we remove).
      menu.IdPressed += id => ShowNameDialog(folder, templates[(int)id]);
      return menu;
    }

    /// <summary>Why <paramref name="template"/>'s file may not go into <paramref name="folder"/>, or null when it may.</summary>
    internal static string FolderError(string folder, QuantumScriptTemplate template) {
      folder = WithSlash(folder);
      if (template.IsSimulation) {
        if (!folder.StartsWith(SimulationFolder, StringComparison.Ordinal)) {
          return $"Gameplay code: create it in {SimulationFolder} or a folder inside it, which the gameplay project compiles.";
        }
        if (folder.StartsWith(GeneratedFolder, StringComparison.Ordinal)) {
          return $"{GeneratedFolder} is the code generator's: create it in another folder of {SimulationFolder}.";
        }
        return null;
      }
      return folder.StartsWith(QuantumUserFolder, StringComparison.Ordinal)
        ? $"Godot script: create it outside {QuantumUserFolder}, which only the gameplay project compiles."
        : null;
    }

    /// <summary>
    /// Why <paramref name="name"/> is refused for <paramref name="template"/>'s file in <paramref name="folder"/>, or null
    /// when the file can be created: the folder must fit (<see cref="FolderError"/>); the name must be an ASCII C#
    /// identifier that starts with a letter and has more than lowercase letters (which are C# keywords or warning
    /// CS8981); the file must not exist; a C# class must not clash with, or hide, a type of the same name in
    /// <see cref="ClashNamespaces"/>.
    /// </summary>
    internal static string NameError(string folder, QuantumScriptTemplate template, string name) {
      if (FolderError(folder, template) is { } folderError) {
        return folderError;
      }
      if (string.IsNullOrEmpty(name)) {
        return "Enter a name.";
      }
      if (!NamePattern.IsMatch(name)) {
        return $"'{name}' is not a valid name: use letters A-Z, digits and _, starting with a letter.";
      }
      if (name.All(c => c is >= 'a' and <= 'z')) {
        return $"'{name}' has only lowercase letters, which C# keeps for keywords: start it with a capital letter.";
      }
      var path = PathOf(folder, template, name);
      if (Godot.FileAccess.FileExists(path)) {
        return $"{path} exists.";
      }
      if (template.IsCSharp && ExistingType(name) is { } existing) {
        return existing.Namespace == "Quantum"
          ? $"The type {existing.FullName} exists."
          : $"A Quantum class '{name}' would hide {existing.FullName} in namespace Quantum.";
      }
      return null;
    }

    /// <summary>The file <paramref name="template"/> writes for <paramref name="name"/> in <paramref name="folder"/>.</summary>
    internal static string PathOf(string folder, QuantumScriptTemplate template, string name) {
      return WithSlash(folder) + name + template.Extension;
    }

    /// <summary>
    /// Writes <paramref name="template"/>'s file for <paramref name="name"/> into <paramref name="folder"/> and tells the
    /// editor's file system. Returns the path, or null with the reason in <paramref name="error"/> (a refused name,
    /// <see cref="NameError"/>, or a failed write); an existing file is never written over.
    /// </summary>
    internal static string CreateScript(string folder, QuantumScriptTemplate template, string name, out string error) {
      error = NameError(folder, template, name);
      if (error != null) {
        return null;
      }
      var path = PathOf(folder, template, name);
      try {
        // CreateNew: a file that appeared since the check is not written over.
        using var stream = new FileStream(ProjectSettings.GlobalizePath(path), FileMode.CreateNew, System.IO.FileAccess.Write);
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(template.Render(name));
      } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
        error = $"cannot create {path}: {e.Message}";
        return null;
      }
      EditorInterface.Singleton.GetResourceFilesystem().UpdateFile(path);
      return path;
    }

    /// <summary>
    /// The name dialog of <paramref name="template"/> for <paramref name="folder"/>: the proposed name, a line with the
    /// file it writes or why the name is refused, and an OK button that is disabled while the name is refused. OK
    /// creates the file, selects it in the dock and opens a script in the script editor. The dialog frees itself when
    /// it closes.
    /// </summary>
    internal static ConfirmationDialog CreateNameDialog(string folder, QuantumScriptTemplate template) {
      var dialog = new ConfirmationDialog { Title = $"Create Quantum {template.Label}" };
      var content = new VBoxContainer();
      var name = new LineEdit { Text = template.DefaultName, SelectAllOnFocus = true, CustomMinimumSize = new Vector2(360, 0) };
      var message = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
      content.AddChild(new Label { Text = template.Description, AutowrapMode = TextServer.AutowrapMode.WordSmart });
      content.AddChild(name);
      content.AddChild(message);
      dialog.AddChild(content);
      dialog.RegisterTextEnter(name);
      dialog.AboutToPopup += () => name.CallDeferred(Control.MethodName.GrabFocus);

      void Validate(string text) {
        var error = NameError(folder, template, text);
        message.Text = error ?? $"Creates {PathOf(folder, template, text)}";
        dialog.GetOkButton().Disabled = error != null;
      }

      // Nodes Godot frees with their connections: C# events are fine here (DEC-082 is about connections we remove).
      name.TextChanged += Validate;
      dialog.Confirmed += () => {
        var path = CreateScript(folder, template, name.Text, out var error);
        if (path == null) {
          GD.PushError($"Quantum: {error}");
          return;
        }
        EditorInterface.Singleton.SelectFile(path);
        if (template.IsCSharp && ResourceLoader.Load(path) is Script script) {
          EditorInterface.Singleton.EditScript(script);
        }
      };
      dialog.VisibilityChanged += () => {
        if (!dialog.Visible) {
          dialog.QueueFree();
        }
      };
      Validate(name.Text);
      return dialog;
    }

    static void ShowNameDialog(string folder, QuantumScriptTemplate template) {
      EditorInterface.Singleton.PopupDialogCentered(CreateNameDialog(folder, template));
    }

    /// <summary>A type named <paramref name="name"/> in one of <see cref="ClashNamespaces"/>, or null.</summary>
    static Type ExistingType(string name) {
      var assemblies = new[] {
        typeof(QuantumScriptCreateMenu).Assembly, // the game assembly
        typeof(Frame).Assembly,                   // the gameplay assembly
        typeof(SystemMainThread).Assembly,        // Quantum.Engine
        typeof(FP).Assembly,
        typeof(Log).Assembly,                     // Quantum.Log: Log, Assert, LogLevel, ...
        typeof(GodotObject).Assembly,
      }.Distinct();
      return assemblies
        .SelectMany(assembly => ClashNamespaces.Select(ns => assembly.GetType($"{ns}.{name}", throwOnError: false)))
        .FirstOrDefault(type => type != null);
    }

    static string WithSlash(string folder) {
      return folder.EndsWith('/') ? folder : folder + "/";
    }
  }
}
#endif
