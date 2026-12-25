#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Diagnostics;
  using System.IO;
  using System.Threading;
  using Godot;

  /// <summary>
  /// Keeps a game's <c>Generated/</c> in step with its <c>.qtn</c> files while the editor runs (DEC-008).
  /// <see cref="Start"/> runs the codegen once, which catches edits made while the editor was closed and regenerates a
  /// deleted <c>Generated/</c>, and then runs it again after every burst of changes under <c>QuantumUser/</c>: a
  /// <c>.qtn</c> file written, added, deleted or renamed, or a folder created, deleted or renamed (a moved folder of
  /// <c>.qtn</c> files raises no file event). Changes inside <c>Generated/</c>, the codegen's own output, are ignored. A
  /// run happens once no change has come for <see cref="DebounceSeconds"/>, so a save that writes a file several times
  /// runs it once. It sees a save from an IDE while the editor is in the background, which a focus check would not.
  /// The runs report through <see cref="QuantumEditorPlugin.RunQtnCodeGen"/>.
  /// Threads: the <see cref="FileSystemWatcher"/> events arrive on pool threads and only store the time of the latest
  /// change; the codegen runs in <see cref="_Process"/> on the editor main thread. Hot reload: Godot keeps the node and
  /// replaces its script instance; the watchers are disposed before (otherwise their directory handles stay open and
  /// their events reach the old instance until the GC collects them) and re-created after the reload. A change in
  /// between is not seen until the next one, or until <c>_Build()</c> runs the codegen before play.
  /// </summary>
  [Tool]
  public partial class QtnFileWatcher : Node, ISerializationListener {
    /// <summary>Seconds without a change before the codegen runs.</summary>
    public const double DebounceSeconds = 0.5;

    const string QtnPattern = "*.qtn";

    /// <summary>A larger buffer than the default 8 KB, so a checkout that touches many files rarely overflows it.</summary>
    const int BufferSize = 64 * 1024;

    // Saved and restored by Godot across a reload, as every field of a Variant type is.
    string _projectDir;
    string _outputDir;
    long _lastChange; // Stopwatch timestamp of the latest change not yet run, 0 for none; written by the event threads
    int _runCount;

    FileSystemWatcher _files;
    FileSystemWatcher _folders;

    /// <summary>Whether the watcher is started and its file system watchers run.</summary>
    public bool IsWatching => _files != null;

    /// <summary>The codegen runs since <see cref="Start"/>, the startup run included.</summary>
    internal int RunCount => _runCount;

    /// <summary>Whether a change is waiting for its run.</summary>
    internal bool RunPending => Interlocked.Read(ref _lastChange) != 0;

    /// <summary>
    /// The result of the run at <see cref="Start"/>, which the editor command line reports
    /// (<see cref="QuantumEditorCommandLine"/>); null before it, and after an assembly reload (not a Variant).
    /// </summary>
    internal QtnCodeGenResult StartResult { get; private set; }

    /// <summary>
    /// Starts watching <c>QuantumUser/</c> of the game in <paramref name="projectDir"/> and runs the codegen once. A game
    /// without <c>QuantumUser/</c> gets the codegen's error from that run and is not watched.
    /// </summary>
    public void Start(string projectDir) {
      if (string.IsNullOrEmpty(projectDir)) {
        throw new ArgumentException("The game folder is required.", nameof(projectDir));
      }
      if (_projectDir != null) {
        throw new InvalidOperationException("The watcher is already started.");
      }
      _projectDir = Path.GetFullPath(projectDir);
      _outputDir = Path.GetFullPath(Path.Combine(_projectDir, QtnCodeGen.OutputFolder));
      _runCount = 0;
      Interlocked.Exchange(ref _lastChange, 0);
      // Watching starts first, so a change made during the run is not lost.
      Watch();
      StartResult = Run();
    }

    /// <summary>Stops watching; a change waiting for its run is dropped.</summary>
    public void Stop() {
      DisposeWatchers();
      _projectDir = null;
      _outputDir = null;
      Interlocked.Exchange(ref _lastChange, 0);
    }

    public override void _Process(double delta) {
      var last = Interlocked.Read(ref _lastChange);
      if (last == 0 || !IsWatching || Stopwatch.GetElapsedTime(last).TotalSeconds < DebounceSeconds) {
        return;
      }
      // A change that arrived meanwhile keeps its time, and its own run follows after the next quiet period.
      if (Interlocked.CompareExchange(ref _lastChange, 0, last) == last) {
        Run();
      }
    }

    public override void _ExitTree() {
      Stop();
    }

    void ISerializationListener.OnBeforeSerialize() {
      DisposeWatchers();
    }

    void ISerializationListener.OnAfterDeserialize() {
      if (_projectDir != null) {
        Watch();
      }
    }

    QtnCodeGenResult Run() {
      ++_runCount;
      return QuantumEditorPlugin.RunQtnCodeGen(_projectDir, reportSummary: false);
    }

    void Watch() {
      var qtnDir = Path.GetFullPath(Path.Combine(_projectDir, QtnCodeGen.QtnFolder));
      if (!Directory.Exists(qtnDir)) {
        return;
      }
      _files = CreateWatcher(qtnDir, QtnPattern, NotifyFilters.FileName | NotifyFilters.LastWrite);
      _folders = CreateWatcher(qtnDir, "", NotifyFilters.DirectoryName);
    }

    FileSystemWatcher CreateWatcher(string path, string filter, NotifyFilters notifyFilter) {
      var watcher = new FileSystemWatcher(path, filter) {
        IncludeSubdirectories = true,
        NotifyFilter = notifyFilter,
        InternalBufferSize = BufferSize,
      };
      watcher.Changed += OnChanged;
      watcher.Created += OnChanged;
      watcher.Deleted += OnChanged;
      watcher.Renamed += OnRenamed;
      watcher.Error += OnError;
      watcher.EnableRaisingEvents = true;
      return watcher;
    }

    void DisposeWatchers() {
      _files?.Dispose();
      _files = null;
      _folders?.Dispose();
      _folders = null;
    }

    // The handlers run on pool threads: no Godot call, nothing that can throw.

    void OnChanged(object sender, FileSystemEventArgs e) {
      if (!IsOutput(e.FullPath)) {
        MarkChanged();
      }
    }

    void OnRenamed(object sender, RenamedEventArgs e) {
      if (!IsOutput(e.FullPath) || !IsOutput(e.OldFullPath)) {
        MarkChanged();
      }
    }

    /// <summary>The watcher's buffer overflowed and events were lost: run, as a change may be among them.</summary>
    void OnError(object sender, ErrorEventArgs e) {
      MarkChanged();
    }

    void MarkChanged() {
      Interlocked.Exchange(ref _lastChange, Stopwatch.GetTimestamp());
    }

    bool IsOutput(string path) {
      var output = _outputDir;
      return output != null && path != null && path.StartsWith(output, StringComparison.OrdinalIgnoreCase)
        && (path.Length == output.Length || path[output.Length] == Path.DirectorySeparatorChar);
    }
  }
}
#endif
