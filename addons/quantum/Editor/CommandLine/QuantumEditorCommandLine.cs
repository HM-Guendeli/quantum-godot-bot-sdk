#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using Godot;

  /// <summary>
  /// The editor's command line, for CI, agents and scripts: a headless editor started with
  /// <c>godot --headless --editor --path &lt;game&gt; -- --quantum-codegen --quantum-bake</c> reports the codegen, bakes
  /// every scene and quits with exit code 0, or 1 on any error, its errors printed. <see cref="CodeGenArgument"/> checks
  /// the codegen that runs when the plugin loads (<see cref="QtnFileWatcher.StartResult"/>), so the run is not repeated;
  /// <see cref="BakeArgument"/> also checks it and then runs "Bake All Scenes", but fails without baking when that
  /// codegen changed generated files: the editor loaded the game's last build, so a bake would use the previous gameplay
  /// types (the rule of <see cref="QuantumEditorPlugin._Build"/> before play). Both wait until the editor is idle (no
  /// scan, no pending rescan or index rebuild) before they run and again before they quit, so the editor's first scan
  /// and the rescan of what they wrote are complete. The prefix <see cref="QuantumCommandLine.Prefix"/> is reserved: an
  /// unknown <c>--quantum-</c> argument fails the run, so a typo never leaves a headless editor running.
  /// The plugin adds it as a child only when the editor's arguments hold a <c>--quantum-</c> argument
  /// (<see cref="Create"/>). Editor main thread, one step per frame.
  /// </summary>
  [Tool]
  public partial class QuantumEditorCommandLine : Node {
    /// <summary>Checks the codegen and quits.</summary>
    public const string CodeGenArgument = QuantumCommandLine.Prefix + "codegen";

    /// <summary>Checks the codegen, bakes every scene and quits.</summary>
    public const string BakeArgument = QuantumCommandLine.Prefix + "bake";

    /// <summary>The exit code of a run without errors.</summary>
    public const int SuccessExitCode = 0;

    /// <summary>The exit code of a run with an error: a codegen or bake error, generated files changed before a bake, an unknown argument.</summary>
    public const int FailureExitCode = 1;

    /// <summary>Frames in a row without a scan, a pending rescan or a pending index rebuild before a step runs.</summary>
    const int IdleFrames = 2;

    enum Stage {
      Running,
      Quitting,
      Done,
    }

    QtnCodeGenResult _codeGen;
    bool _bake;
    bool _argumentsValid;
    Stage _stage;
    int _idleFrames;
    bool _passed;
    string _bakeOutcome = "not run";

    /// <summary>
    /// The command line of <paramref name="arguments"/> (the editor's, with and without <c>--</c>), or
    /// <see langword="null"/> when they hold no <c>--quantum-</c> argument. An unknown one is reported here, with
    /// <c>GD.PushError</c>, and fails the run. <paramref name="codeGen"/> is the result of the codegen run at the
    /// plugin's load.
    /// </summary>
    internal static QuantumEditorCommandLine Create(IEnumerable<string> arguments, QtnCodeGenResult codeGen) {
      var ours = arguments.Where(a => a.StartsWith(QuantumCommandLine.Prefix, StringComparison.Ordinal)).ToList();
      if (ours.Count == 0) {
        return null;
      }
      var unknown = ours.Where(a => a != CodeGenArgument && a != BakeArgument).Distinct().ToList();
      foreach (var argument in unknown) {
        GD.PushError($"Quantum: unknown editor argument '{argument}'; the editor takes {CodeGenArgument} and {BakeArgument}.");
      }
      return new QuantumEditorCommandLine {
        Name = nameof(QuantumEditorCommandLine),
        _codeGen = codeGen ?? throw new ArgumentNullException(nameof(codeGen)),
        _bake = ours.Contains(BakeArgument),
        _argumentsValid = unknown.Count == 0,
      };
    }

    public override void _Process(double delta) {
      if (_stage == Stage.Done) {
        return;
      }
      var plugin = GetParent<QuantumEditorPlugin>();
      var busy = EditorInterface.Singleton.GetResourceFilesystem().IsScanning() || plugin.RescanPending || plugin.AssetIndexRebuildPending;
      _idleFrames = busy ? 0 : _idleFrames + 1;
      if (_idleFrames < IdleFrames) {
        return;
      }
      _idleFrames = 0;
      if (_stage == Stage.Running) {
        _passed = _argumentsValid && Run();
        _stage = Stage.Quitting;
        return;
      }
      _stage = Stage.Done;
      var exitCode = _passed ? SuccessExitCode : FailureExitCode;
      GD.Print($"Quantum: editor command line {(_passed ? "passed" : "failed")}: Qtn CodeGen {(_codeGen.Success ? "succeeded" : "failed")} " +
        $"({_codeGen.WrittenFiles.Count} files written, {_codeGen.DeletedFiles.Count} deleted), bake {_bakeOutcome}; exit code {exitCode}.");
      GetTree().Quit(exitCode);
    }

    /// <summary>Checks the codegen and bakes when asked; the codegen and the bake have printed their errors.</summary>
    bool Run() {
      if (!_codeGen.Success || !_bake) {
        return _codeGen.Success;
      }
      var changed = _codeGen.WrittenFiles.Count + _codeGen.DeletedFiles.Count;
      if (changed > 0) {
        GD.PushError($"Quantum: Qtn CodeGen changed {changed} generated files after the game's last build, so a bake would use the previous gameplay types; build the game and run {BakeArgument} again.");
        return false;
      }
      var baked = QuantumEditorPlugin.BakeProjectScenes(Array.Empty<string>(), all: true, reportSummary: true);
      _bakeOutcome = baked ? "succeeded" : "failed";
      return baked;
    }
  }
}
#endif
