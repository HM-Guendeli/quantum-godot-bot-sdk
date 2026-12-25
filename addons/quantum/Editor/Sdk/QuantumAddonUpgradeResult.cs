#if TOOLS
namespace Quantum.Editor {
  /// <summary>What <see cref="QuantumAddonUpgrader.Upgrade(string)"/> did, or why it did nothing.</summary>
  public sealed class QuantumAddonUpgradeResult {
    /// <summary>The error, or <see langword="null"/> when the upgrade succeeded.</summary>
    public string Error { get; internal set; }

    /// <summary>Whether <c>addons/quantum/</c> was replaced and nothing is left to clean up.</summary>
    public bool Success => Error == null;

    /// <summary>The archive the upgrade read.</summary>
    public string ArchivePath { get; internal set; }

    /// <summary>The files of the new <c>addons/quantum/</c>; 0 when it was not replaced.</summary>
    public int FileCount { get; internal set; }

    /// <summary>The result as the editor prints it.</summary>
    public override string ToString() {
      return Success
        ? $"Quantum addon upgraded from '{ArchivePath}': addons/quantum/ replaced, {FileCount} files. Rebuild the project, then restart the editor."
        : $"Quantum addon upgrade from '{ArchivePath}' failed: {Error}";
    }
  }
}
#endif
