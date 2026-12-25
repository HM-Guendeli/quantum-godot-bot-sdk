using System.Text;
using Quantum;
using Unity2Godot;

// dotnet run -- <Assets folder of the Unity Bot SDK sample> [<Godot project folder>]
// See README.md. The exit code is 0 when everything was converted.

if (args.Length is 0 or > 2 || !Directory.Exists(args[0])) {
  Console.Error.WriteLine("usage: dotnet run -- <Unity sample>/Assets [<Godot project folder>]");
  return 2;
}
var project = Path.GetFullPath(args.Length > 1 ? args[1] : "../..");
if (!File.Exists(Path.Combine(project, "project.godot"))) {
  Console.Error.WriteLine($"{project} has no project.godot");
  return 2;
}

Frame.InitStatic();
const string Database = "QuantumUser/Resources/DB";
const string Compiled = Database + "/CircuitExport";
const string Output = "Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests/Documents/Unity";
var unity = Path.GetFullPath(args[0]);
var scripts = new UnityScripts(unity);
var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
var guids = new Dictionary<string, string>();
var errors = 0;

foreach (var file in Directory.EnumerateFiles(Path.Combine(unity, Compiled), "*.asset", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)) {
  ConvertFile(file, Path.Combine(Output, Path.GetFileName(Path.GetDirectoryName(file))!));
}
ConvertFile(Path.Combine(unity, Database, "1 - Collectors Sample/SystemsConfig_CollectorsSample.asset"), "Collectors/Assets");
ConvertFile(Path.Combine(unity, Database, "2 - Spellcaster Sample/SystemsConfig_SpellcasterSample.asset"), "Spellcaster/Assets");
foreach (var enemy in new[] { "Skeleton_Knight", "Skeleton_Necromancer", "Skeleton_Soldier" }) {
  ConvertFile(Path.Combine(unity, Database, $"2 - Spellcaster Sample/KCC_Config/{enemy}.asset"), "Spellcaster/Assets");
}
Console.WriteLine($"{written.Count} assets written, {errors} errors");
return errors == 0 ? 0 : 1;

// The file's main asset keeps the file's name; the others go to a folder of that name.
void ConvertFile(string file, string folder) {
  var name = Path.GetFileNameWithoutExtension(file);
  foreach (var document in UnityYaml.Load(file)) {
    var asset = document.Body.Text("m_Name");
    try {
      var type = scripts.Find(document.Body.Map("m_Script"));
      var writer = new PropertyWriter(name + "|" + asset, document.Body);
      writer.Object(type, document.Body, "");
      writer.CheckReferences();
      var guid = document.Body.Map("Identifier").Map("Guid").Text("Value");
      if (!guids.TryAdd(guid, asset)) {
        throw new InvalidDataException($"has the GUID of {guids[guid]}");
      }
      Write(asset == name ? $"{folder}/{name}.tres" : $"{folder}/{name}/{asset}.tres", type, guid, writer);
    } catch (Exception e) {
      ++errors;
      Console.Error.WriteLine($"error: {name}|{asset}: {e.Message}");
    }
  }
}

void Write(string path, Type type, string guid, PropertyWriter writer) {
  if (!written.Add(path)) {
    throw new InvalidDataException($"{path} is written twice");
  }
  var text = new StringBuilder("[gd_resource type=\"Resource\" script_class=\"QuantumAsset\" format=3]\n\n"
    + "[ext_resource type=\"Script\" path=\"res://addons/quantum/Runtime/Assets/QuantumAsset.cs\" id=\"1_asset\"]\n\n"
    + $"[resource]\nscript = ExtResource(\"1_asset\")\nAssetType = \"{type.FullName}\"\nGuid = {guid}\n");
  var target = Path.Combine(project, path);
  Directory.CreateDirectory(Path.GetDirectoryName(target)!);
  File.WriteAllText(target, text.Append(writer.Text).ToString());
}
