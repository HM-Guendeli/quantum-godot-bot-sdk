#if TOOLS
namespace Quantum.Editor {
  using Godot;

  /// <summary>
  /// The file dialog of "Project → Tools → Quantum → Upgrade Quantum from archive…": asks for the addon's zip or tgz,
  /// runs <see cref="QuantumAddonUpgrader.Upgrade(string)"/> on it and prints the result to the editor output (an error
  /// through <see cref="GD.PushError(string)"/>). Created and freed by <see cref="QuantumEditorPlugin"/>. Editor main
  /// thread.
  /// </summary>
  [Tool]
  public partial class QuantumAddonUpgradeDialog : EditorFileDialog {
    public QuantumAddonUpgradeDialog() {
      FileMode = FileModeEnum.OpenFile; // sets a default title, so the title comes after it
      Title = "Upgrade Quantum from the addon zip or tgz";
      Access = AccessEnum.Filesystem;
      Filters = new[] { "*.zip, *.tgz ; Quantum Godot addon archive" };
      FileSelected += OnFileSelected;
    }

    static void OnFileSelected(string path) {
      var result = QuantumAddonUpgrader.Upgrade(path);
      if (result.Success) {
        GD.Print(result.ToString());
      } else {
        GD.PushError(result.ToString());
      }
    }
  }
}
#endif
