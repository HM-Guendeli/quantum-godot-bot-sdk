namespace Quantum.Tests {
  using System;
  using System.Collections.Generic;
  using System.IO;
  using System.Linq;
  using Quantum.BotSDK.Editor;
  using Assert = NUnit.Framework.Assert;

  /// <summary>The sample's three documents, imported from Unity.</summary>
  public class SampleDocumentTests {
    static BotCompilerResult Compile(string file) {
      var result = BotCompiler.Compile(DocumentFiles.Load(file), Path.GetFileNameWithoutExtension(file));
      Assert.That(result.Messages, Is.Empty);
      return result;
    }

    static Dictionary<long, AssetObject> LoadAssets(string folder, string document) {
      return Directory.EnumerateFiles(Path.Combine(AssetFiles.ProjectFolder, folder), "*.tres", SearchOption.AllDirectories)
        .Where(f => Path.GetRelativePath(Path.Combine(AssetFiles.ProjectFolder, folder), f).Split(Path.DirectorySeparatorChar)[1].StartsWith(document, StringComparison.Ordinal))
        .Select(AssetFiles.Load).ToDictionary(a => a.Guid.Value);
    }

    static void AssertSame(Dictionary<long, AssetObject> expected, BotCompilerResult actual) {
      Assert.That(actual.Assets.Select(a => a.Asset.Guid.Value), Is.EquivalentTo(expected.Keys));
      var differences = actual.Assets.SelectMany(a => AssetComparer.Compare(expected[a.Asset.Guid.Value], a.Asset).Select(d => $"{a.Name}.{d}"));
      Assert.That(differences, Is.Empty);
    }

    [TestCase("Collectors/AI/CollectorHFSM.tres", 25)]
    [TestCase("Collectors/AI/CollectorBT.tres", 14)]
    [TestCase("Spellcaster/AI/SpellcasterUT.tres", 49)]
    public void CompilesToTheAssetsOfUnity(string file, int count) {
      var unity = LoadAssets("Quantum.Dotnet/Quantum.Simulation.Dotnet.Tests/Documents/Unity", Path.GetFileNameWithoutExtension(file));
      Assert.That(unity, Has.Count.EqualTo(count));
      AssertSame(unity, Compile(file));
    }

    [TestCase("Collectors/AI/CollectorHFSM.tres")]
    [TestCase("Collectors/AI/CollectorBT.tres")]
    [TestCase("Spellcaster/AI/SpellcasterUT.tres")]
    public void AssetsOfTheProjectAreUpToDate(string file) {
      AssertSame(LoadAssets("QuantumUser/Resources/DB/CircuitExport", Path.GetFileNameWithoutExtension(file)), Compile(file));
    }
  }
}
