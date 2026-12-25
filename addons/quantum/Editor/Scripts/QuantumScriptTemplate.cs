#if TOOLS
namespace Quantum.Editor {
  /// <summary>
  /// One item of "Create New → Quantum Script" (<see cref="QuantumScriptCreateMenu"/>): the file it writes from its
  /// template, where that file may go, and the name the name dialog proposes. The table is
  /// <see cref="QuantumScriptTemplates.All"/>.
  /// </summary>
  public sealed class QuantumScriptTemplate {
    /// <summary>The placeholder in <see cref="Text"/> that the name replaces, Unity's.</summary>
    public const string NamePlaceholder = "#SCRIPTNAME#";

    public QuantumScriptTemplate(string label, string description, string defaultName, string extension, bool isSimulation, string text) {
      Label = label;
      Description = description;
      DefaultName = defaultName;
      Extension = extension;
      IsSimulation = isSimulation;
      Text = text;
    }

    /// <summary>The menu item's text, Unity's item name where Unity has the item.</summary>
    public string Label { get; }

    /// <summary>What the file holds, the item's tooltip.</summary>
    public string Description { get; }

    /// <summary>The name the dialog proposes, Unity's default file name without its extension.</summary>
    public string DefaultName { get; }

    /// <summary>The file extension, with its dot: <c>.cs</c> or <c>.qtn</c>.</summary>
    public string Extension { get; }

    /// <summary>
    /// <see langword="true"/> for gameplay code (and <c>.qtn</c> files), which goes under
    /// <c>res://QuantumUser/Simulation/</c>; <see langword="false"/> for a Godot script, which goes outside
    /// <c>res://QuantumUser/</c>.
    /// </summary>
    public bool IsSimulation { get; }

    /// <summary>Whether the file is a C# class named after the file.</summary>
    public bool IsCSharp => Extension == ".cs";

    /// <summary>The template, with <see cref="NamePlaceholder"/> for the class name.</summary>
    public string Text { get; }

    /// <summary>The file's content for the class or file name <paramref name="name"/>.</summary>
    public string Render(string name) {
      return Text.Replace(NamePlaceholder, name);
    }
  }
}
#endif
