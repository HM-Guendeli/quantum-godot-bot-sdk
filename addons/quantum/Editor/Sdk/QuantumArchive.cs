#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;
  using System.Formats.Tar;
  using System.IO;
  using System.IO.Compression;

  /// <summary>
  /// Reads a zip or a gzip-compressed tar (<c>.tgz</c>) from outside, in memory, with .NET's own
  /// <see cref="ZipArchive"/>, <see cref="GZipStream"/> and <see cref="TarReader"/>. Every entry, read or not, must have
  /// a safe relative path and be a regular file (or an empty directory, which is skipped), and each name must appear
  /// once; one failing entry refuses the whole archive. Only the entries the caller selects are read, within a size
  /// budget. Nothing is written to disk. Used by the addon upgrade and by the SDK update tool
  /// (<c>tools/sdk-update.cs</c>); no state. Thread: caller's.
  /// </summary>
  public static class QuantumArchive {
    /// <summary>The largest entry read; the largest file of a Quantum release is about 3 MB.</summary>
    public const long MaxEntryBytes = 64L * 1024 * 1024;

    /// <summary>The largest total read from an archive and the archives inside it, the start of a read budget.</summary>
    public const long MaxTotalBytes = 512L * 1024 * 1024;

    /// <summary>Windows device names, which are not files in any folder.</summary>
    static readonly HashSet<string> DeviceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
      "CON", "PRN", "AUX", "NUL",
      "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
      "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    const int UnixFileTypeMask = 0xF000;
    const int UnixRegularFile = 0x8000;
    const int UnixDirectory = 0x4000;
    const int DosDirectoryAttribute = 0x10;

    /// <summary>
    /// Whether <paramref name="stream"/> starts with the gzip magic bytes (a <c>.tgz</c>); otherwise it is read as a
    /// zip. Leaves the stream at the position it had.
    /// </summary>
    public static bool IsGzip(Stream stream) {
      var start = stream.Position;
      Span<byte> magic = stackalloc byte[2];
      var isGzip = stream.ReadAtLeast(magic, magic.Length, throwOnEndOfStream: false) == magic.Length
        && magic[0] == 0x1F && magic[1] == 0x8B;
      stream.Position = start;
      return isGzip;
    }

    /// <summary>
    /// Checks every entry of the zip or gzip tar in <paramref name="stream"/> (from its current position) and returns
    /// the contents of the files whose <c>/</c>-separated path <paramref name="select"/> accepts, sorted ordinally.
    /// Each read entry may have at most <see cref="MaxEntryBytes"/>; all reads together at most
    /// <paramref name="remaining"/> bytes, which this reduces (a tar's unread entries count too, since they are
    /// decompressed). Throws <see cref="InvalidDataException"/> naming <paramref name="archiveName"/> and the first
    /// entry that fails a check.
    /// </summary>
    public static SortedDictionary<string, byte[]> Read(Stream stream, string archiveName, Func<string, bool> select, ref long remaining) {
      return IsGzip(stream)
        ? ReadTar(stream, archiveName, select, ref remaining)
        : ReadZip(stream, archiveName, select, ref remaining);
    }

    /// <summary>
    /// Checks a relative <c>/</c>-separated file path: not empty, not rooted, no drive or stream (<c>:</c>), no empty,
    /// <c>.</c> or <c>..</c> segment, no control character, no Windows device name, no segment ending in a dot or a
    /// space (Windows drops them, so two names would be one file). Returns the reason, or <see langword="null"/> when
    /// the path is safe.
    /// </summary>
    public static string CheckRelativePath(string path) {
      if (string.IsNullOrEmpty(path)) {
        return "empty path";
      }
      if (path[0] == '/' || path[0] == '\\') {
        return "absolute path";
      }
      if (path.Contains(':')) {
        return "drive or stream part";
      }
      foreach (var c in path) {
        if (char.IsControl(c)) {
          return "control character";
        }
      }
      foreach (var segment in path.Split('/', '\\')) {
        if (segment.Length == 0 || segment == "." || segment == "..") {
          return "empty, '.' or '..' segment";
        }
        if (segment.EndsWith('.') || segment.EndsWith(' ')) {
          return "segment ending in a dot or a space";
        }
        var dot = segment.IndexOf('.');
        if (DeviceNames.Contains(dot < 0 ? segment : segment.Substring(0, dot))) {
          return "Windows device name";
        }
      }
      return null;
    }

    /// <summary>
    /// A zip: a directory entry (a name ending in <c>/</c>) must be empty and is skipped; any other entry must be a
    /// regular file by its Unix mode and DOS attributes. Unselected entries are not decompressed.
    /// </summary>
    static SortedDictionary<string, byte[]> ReadZip(Stream stream, string archiveName, Func<string, bool> select, ref long remaining) {
      using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
      var names = new HashSet<string>(StringComparer.Ordinal);
      var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
      var selected = new List<(string Path, ZipArchiveEntry Entry)>();
      foreach (var entry in archive.Entries) {
        var name = entry.FullName;
        var unixType = (entry.ExternalAttributes >> 16) & UnixFileTypeMask;
        if (name.EndsWith('/') || name.EndsWith('\\')) {
          CheckDirectory(archiveName, name, entry.Length != 0 || (unixType != 0 && unixType != UnixDirectory));
          continue;
        }
        if ((unixType != 0 && unixType != UnixRegularFile) || (entry.ExternalAttributes & DosDirectoryAttribute) != 0) {
          throw Refused(archiveName, name, "not a regular file (a link, device or directory)");
        }
        var path = CheckedFilePath(archiveName, name, names);
        if (select(path)) {
          selected.Add((path, entry));
        }
      }
      // Read only after every entry passed its checks.
      foreach (var (path, entry) in selected) {
        files.Add(path, ReadZipEntry(archiveName, entry, ref remaining));
      }
      return files;
    }

    /// <summary>
    /// A gzip tar: regular files only; a directory entry must be empty and is skipped, and a pax global header (archive
    /// metadata, as <c>git archive</c> writes) is skipped. Links, devices and every other type are refused. The tar
    /// header's size is exact, so it is checked before any data is read.
    /// </summary>
    static SortedDictionary<string, byte[]> ReadTar(Stream stream, string archiveName, Func<string, bool> select, ref long remaining) {
      using var gzip = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
      using var reader = new TarReader(gzip, leaveOpen: true);
      var names = new HashSet<string>(StringComparer.Ordinal);
      var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
      while (reader.GetNextEntry() is { } entry) {
        var name = entry.Name;
        if (entry.Length > remaining) {
          throw Refused(archiveName, name, "larger than the update reads");
        }
        remaining -= entry.Length;
        switch (entry.EntryType) {
          case TarEntryType.GlobalExtendedAttributes:
            continue;
          case TarEntryType.Directory:
            CheckDirectory(archiveName, name, entry.Length != 0);
            continue;
          case TarEntryType.RegularFile:
          case TarEntryType.V7RegularFile:
            break;
          default:
            throw Refused(archiveName, name, $"not a regular file ({entry.EntryType})");
        }
        var path = CheckedFilePath(archiveName, name, names);
        if (select(path)) {
          if (entry.Length > MaxEntryBytes) {
            throw Refused(archiveName, name, "larger than the update reads");
          }
          var content = new byte[entry.Length];
          entry.DataStream?.ReadExactly(content);
          files.Add(path, content);
        }
      }
      return files;
    }

    static void CheckDirectory(string archiveName, string name, bool hasContentOrOtherType) {
      if (hasContentOrOtherType) {
        throw Refused(archiveName, name, "a directory entry with content or of another type");
      }
      var reason = CheckRelativePath(name.TrimEnd('/', '\\'));
      if (reason != null) {
        throw Refused(archiveName, name, reason);
      }
    }

    /// <summary>The checked file path, <c>\</c> turned into <c>/</c>; each name must appear once.</summary>
    static string CheckedFilePath(string archiveName, string name, HashSet<string> names) {
      var reason = CheckRelativePath(name);
      if (reason != null) {
        throw Refused(archiveName, name, reason);
      }
      var path = name.Replace('\\', '/');
      if (!names.Add(path)) {
        throw Refused(archiveName, name, "the name appears twice");
      }
      return path;
    }

    static InvalidDataException Refused(string archiveName, string entryName, string reason) {
      return new InvalidDataException($"Refused entry '{entryName}' in {archiveName}: {reason}.");
    }

    /// <summary>
    /// Reads a zip entry, trusting neither its declared size nor its compression ratio: at most
    /// <see cref="MaxEntryBytes"/>, and at most <paramref name="remaining"/> bytes, which it reduces.
    /// </summary>
    static byte[] ReadZipEntry(string archiveName, ZipArchiveEntry entry, ref long remaining) {
      var limit = Math.Min(MaxEntryBytes, remaining);
      if (entry.Length > limit) {
        throw Refused(archiveName, entry.FullName, $"larger than the update reads ({entry.Length} bytes)");
      }
      using var input = entry.Open();
      using var output = new MemoryStream((int)entry.Length);
      var buffer = new byte[81920];
      int read;
      while ((read = input.Read(buffer, 0, buffer.Length)) > 0) {
        if (output.Length + read > limit) {
          throw Refused(archiveName, entry.FullName, "larger than the update reads");
        }
        output.Write(buffer, 0, read);
      }
      remaining -= output.Length;
      return output.ToArray();
    }
  }
}
#endif
