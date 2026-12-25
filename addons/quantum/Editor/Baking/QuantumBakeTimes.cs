#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using System.IO;
  using System.Text.Json;
  using Godot;

  /// <summary>
  /// The bake stamps of a project's recorded scenes, kept per machine (DEC-103) in <see cref="FileName"/> inside the
  /// project data folder (<c>.godot/</c>), which is not committed: scene path → <see cref="QuantumBakeStamp"/>, written
  /// as <c>{ "time": &lt;seconds&gt;, "gameplay_mvid": "&lt;GUID&gt;" }</c>, the time being the newest modification
  /// time (seconds since the Unix epoch) of the scene file and its dependencies when it was baked, and the MVID that of
  /// the gameplay assembly a level's or entity prototype scene's outputs were baked with (<see cref="GameplayMvid"/>; absent for a view
  /// scene). A file that is missing (a fresh clone) or does not read, also one written before the MVIDs (a time per
  /// scene), counts as empty, so every recorded scene is stale and the next bake writes it again. The JSON is written
  /// deterministically (scenes sorted ordinally, <c>\n</c> line ends). Editor main thread.
  /// </summary>
  internal static class QuantumBakeTimes {
    /// <summary>The file's path relative to the project data folder.</summary>
    public const string FileName = "quantum/bake_times.json";

    const string TimeKey = "time";
    const string GameplayMvidKey = "gameplay_mvid";

    /// <summary>
    /// The MVID of the gameplay assembly (<c>Quantum.Simulation</c>) loaded now, whose types a bake reads. The editor
    /// loads a new one after each build; builds are deterministic, so a rebuild of unchanged sources keeps it.
    /// </summary>
    public static Guid GameplayMvid => typeof(Frame).Assembly.ManifestModule.ModuleVersionId;

    /// <summary>
    /// The file of the project under <paramref name="root"/>: <c>&lt;root&gt;.godot/quantum/bake_times.json</c>, or
    /// <c>godot/</c> when the project setting <c>application/config/use_hidden_project_data_directory</c> is off, as
    /// Godot names the folder.
    /// </summary>
    public static string PathOf(string root) {
      var hidden = ProjectSettings.GetSetting("application/config/use_hidden_project_data_directory", true).AsBool();
      return root + (hidden ? ".godot/" : "godot/") + FileName;
    }

    /// <summary>The bake stamps of the project under <paramref name="root"/>; empty when the file is missing or does not read.</summary>
    public static SortedDictionary<string, QuantumBakeStamp> Load(string root) {
      var stamps = new SortedDictionary<string, QuantumBakeStamp>(StringComparer.Ordinal);
      var file = ProjectSettings.GlobalizePath(PathOf(root));
      if (!File.Exists(file)) {
        return stamps;
      }
      try {
        using var document = JsonDocument.Parse(File.ReadAllBytes(file));
        foreach (var scene in document.RootElement.EnumerateObject()) {
          var time = scene.Value.GetProperty(TimeKey).GetInt64();
          Guid? mvid = scene.Value.TryGetProperty(GameplayMvidKey, out var value) ? value.GetGuid() : null;
          stamps[scene.Name] = new QuantumBakeStamp(time, mvid);
        }
      } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or KeyNotFoundException) {
        stamps.Clear();
      }
      return stamps;
    }

    /// <summary>Writes <paramref name="stamps"/> as the bake stamps of the project under <paramref name="root"/>; false with an error when it cannot.</summary>
    public static bool Save(string root, SortedDictionary<string, QuantumBakeStamp> stamps, List<string> errors) {
      var path = PathOf(root);
      try {
        var file = ProjectSettings.GlobalizePath(path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, ToBytes(stamps));
        return true;
      } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
        errors.Add($"{path}: cannot be written ({e.Message}).");
        return false;
      }
    }

    static byte[] ToBytes(SortedDictionary<string, QuantumBakeStamp> stamps) {
      using var stream = new MemoryStream();
      using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, NewLine = "\n" })) {
        writer.WriteStartObject();
        foreach (var (scene, stamp) in stamps) {
          writer.WriteStartObject(scene);
          writer.WriteNumber(TimeKey, stamp.Time);
          if (stamp.GameplayMvid is { } mvid) {
            writer.WriteString(GameplayMvidKey, mvid);
          }
          writer.WriteEndObject();
        }
        writer.WriteEndObject();
      }
      stream.WriteByte((byte)'\n');
      return stream.ToArray();
    }
  }
}
#endif
