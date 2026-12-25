namespace Quantum {
  /// <summary>
  /// The messages of the state inspector between the game and the editor's "Quantum State" panel, over Godot's debugger
  /// channel (DEC-039): their names, the order of their slots and the limits both sides keep. The editor pulls; the game
  /// answers each pull once. A command is not answered: the next pull shows its effect (<c>Runtime/State/README.md</c>).
  /// </summary>
  internal static class QuantumStateProtocol {
    /// <summary>The capture name: every message starts with it and <c>:</c>.</summary>
    public const string Capture = "quantum_state";

    /// <summary>Game → editor, once when the capture is registered: this instance answers pulls.</summary>
    public const string Ready = "ready";

    /// <summary>Editor → game: a <see cref="QuantumStateRequest"/>.</summary>
    public const string Pull = "pull";

    /// <summary>Game → editor: the answer to one pull.</summary>
    public const string Frame = "frame";

    /// <summary>Editor → game: a <see cref="QuantumStateCommand"/>, sent as a Quantum <c>DebugCommand</c>; no answer.</summary>
    public const string Command = "cmd";

    /// <summary>The full name of <see cref="Ready"/>, as the game sends it.</summary>
    public const string ReadyMessage = Capture + ":" + Ready;

    /// <summary>The full name of <see cref="Pull"/>, as the editor sends it.</summary>
    public const string PullMessage = Capture + ":" + Pull;

    /// <summary>The full name of <see cref="Frame"/>, as the game sends it.</summary>
    public const string FrameMessage = Capture + ":" + Frame;

    /// <summary>The full name of <see cref="Command"/>, as the editor sends it.</summary>
    public const string CommandMessage = Capture + ":" + Command;

    /// <summary>
    /// Game → editor, pushed, not pulled: one client's frame dump after a checksum error
    /// (<see cref="QuantumFrameDumpSender"/>), for the "Quantum Frame Diff" panel.
    /// </summary>
    public const string Dump = "dump";

    /// <summary>The full name of <see cref="Dump"/>, as the game sends it.</summary>
    public const string DumpMessage = Capture + ":" + Dump;

    /// <summary>
    /// The largest compressed dump one <see cref="Dump"/> message carries: Godot's debugger peer drops a message larger
    /// than its 8 MiB buffer, so a dump past half of it is not sent.
    /// </summary>
    public const int MaxDumpBytes = 4 << 20;

    /// <summary>The rows the panel shows per page.</summary>
    public const int PageSize = 100;

    /// <summary>The most rows one reply holds; a larger page size is cut to it.</summary>
    public const int MaxPageSize = 200;

    /// <summary>The most entities whose dump one reply holds; further unfolded entities are ignored.</summary>
    public const int MaxUnfolded = 32;

    // Pull slots, in order.
    public const int PullRunner = 0;
    public const int PullVerified = 1;
    public const int PullWith = 2;
    public const int PullWithout = 3;
    public const int PullPageStart = 4;
    public const int PullPageSize = 5;
    public const int PullUnfolded = 6;
    public const int PullRunnerUnfolded = 7;
    public const int PullGlobalsUnfolded = 8;
    public const int PullComponentNames = 9;
    public const int PullSystemsUnfolded = 10;
    public const int PullSlots = 11;

    // Frame slots, in order.
    public const int FrameRunners = 0;
    public const int FrameRunner = 1;
    public const int FrameNumber = 2;
    public const int FrameVerified = 3;
    public const int FrameEntityCount = 4;
    public const int FrameMatchingCount = 5;
    public const int FramePageStart = 6;
    public const int FrameRows = 7;
    public const int FrameDumpRefs = 8;
    public const int FrameDumps = 9;
    public const int FrameDumpViews = 10;
    public const int FrameRunnerDump = 11;
    public const int FrameGlobalsDump = 12;
    public const int FrameComponentNames = 13;
    public const int FrameCommands = 14;
    public const int FrameSystems = 15;
    public const int FrameSystemNames = 16;
    public const int FrameSlots = 17;

    /// <summary>A system's flag in <see cref="FrameSystems"/>: enabled itself.</summary>
    public const int SystemEnabledSelf = 1;

    /// <summary>A system's flag in <see cref="FrameSystems"/>: enabled with all its parents, so it runs.</summary>
    public const int SystemEnabledInHierarchy = 2;

    // Command slots, in order.
    public const int CommandRunner = 0;
    public const int CommandKind = 1;
    public const int CommandEntityIndex = 2;
    public const int CommandEntityVersion = 3;
    public const int CommandComponent = 4;
    public const int CommandSystem = 5;
    public const int CommandSlots = 6;

    // Dump slots, in order.
    public const int DumpRunner = 0;
    public const int DumpFrame = 1;
    public const int DumpActor = 2;
    public const int DumpActorName = 3;
    public const int DumpText = 4;
    public const int DumpSlots = 5;

    // Command kinds.
    /// <summary>Destroys the entity (<c>DebugCommand.CreateDestroyPayload</c>).</summary>
    public const int DestroyEntity = 0;

    /// <summary>Removes the component from the entity (<c>DebugCommand.CreateRemoveComponentPayload</c>).</summary>
    public const int RemoveComponent = 1;

    /// <summary>Enables or disables the system (<c>DebugCommand.CreateToggleSystemPayload</c>).</summary>
    public const int ToggleSystem = 2;
  }
}
