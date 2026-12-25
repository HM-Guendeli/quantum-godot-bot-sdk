#if TOOLS
namespace Quantum.Editor {
  using System;
  using System.Collections.Generic;

  /// <summary>
  /// The line diff of Unity's <c>QuantumFrameDifferGUI</c>, without its GUI: the dumps of one frame, one per client, are
  /// aligned on the lines of a reference dump, so the same row of every dump shows the same part of the frame. Each
  /// other dump is diffed against the reference with a longest common subsequence of lines, after the common first and
  /// last lines are cut off and, as Unity does to bound its memory, in slices of at most <see cref="MaxSlice"/> lines;
  /// unmatched lines between two matches are paired as modified lines, the rest are added (only in that dump) or removed
  /// (only in the reference), and a row with no line of a dump is empty in it (null). Unlike Unity's, lines a dump adds
  /// after the reference's last line are kept. Ordinal comparison. Not thread-safe; used on the editor main thread.
  /// </summary>
  internal sealed class QuantumFrameDiff {
    /// <summary>The most lines of each side one LCS table covers (Unity's <c>MaxSlice</c> is 5000; 2000 keeps the table at 8 MB).</summary>
    internal const int MaxSlice = 2000;

    static readonly string[] LineBreaks = { "\r\n", "\r", "\n" };

    List<string>[] _lines = Array.Empty<List<string>>();
    int[] _diffs = Array.Empty<int>();
    int _reference;

    /// <summary>The number of dumps.</summary>
    public int Columns => _lines.Length;

    /// <summary>The number of aligned rows, the same in every dump.</summary>
    public int RowCount => _lines.Length > 0 ? _lines[0].Count : 0;

    /// <summary>The dump every other one is compared with.</summary>
    public int Reference => _reference;

    /// <summary>The line of dump <paramref name="column"/> in <paramref name="row"/>, null when the dump has none there.</summary>
    public string Line(int column, int row) => _lines[column][row];

    /// <summary>The rows of dump <paramref name="column"/> that differ from the reference; 0 for the reference.</summary>
    public int Diffs(int column) => _diffs[column];

    /// <summary>How the line of dump <paramref name="column"/> in <paramref name="row"/> compares with the reference's.</summary>
    public QuantumFrameDiffKind Kind(int column, int row) {
      var line = _lines[column][row];
      var reference = _lines[_reference][row];
      if (column == _reference || string.Equals(line, reference, StringComparison.Ordinal)) {
        return QuantumFrameDiffKind.Same;
      }
      return line == null ? QuantumFrameDiffKind.Removed : reference == null ? QuantumFrameDiffKind.Added : QuantumFrameDiffKind.Modified;
    }

    /// <summary>Whether any dump differs from the reference in <paramref name="row"/>.</summary>
    public bool Differs(int row) {
      for (var column = 0; column < _lines.Length; ++column) {
        if (Kind(column, row) != QuantumFrameDiffKind.Same) {
          return true;
        }
      }
      return false;
    }

    /// <summary>
    /// The first row after <paramref name="row"/> (<paramref name="direction"/> 1) or before it (-1) where a dump
    /// differs, or -1 when there is none.
    /// </summary>
    public int NextDifference(int row, int direction) {
      for (var i = row + direction; i >= 0 && i < RowCount; i += direction) {
        if (Differs(i)) {
          return i;
        }
      }
      return -1;
    }

    /// <summary>Aligns <paramref name="dumps"/> on dump <paramref name="reference"/> (cut into range).</summary>
    public void Compute(IReadOnlyList<string> dumps, int reference) {
      _reference = dumps.Count == 0 ? 0 : Math.Clamp(reference, 0, dumps.Count - 1);
      _lines = new List<string>[dumps.Count];
      _diffs = new int[dumps.Count];
      if (dumps.Count == 0) {
        return;
      }
      var baseLines = Split(dumps[_reference]);
      var others = new string[dumps.Count][];
      // Per other dump and reference line i: the matched or modified line (-1: removed), and the dump's own lines
      // placed before reference line i (the last entry: after the reference's last line).
      var paired = new int[dumps.Count][];
      var insertStart = new int[dumps.Count][];
      var insertCount = new int[dumps.Count][];
      var matches = new List<(int A, int B)>();
      ushort[,] table = null;
      for (var column = 0; column < dumps.Count; ++column) {
        if (column == _reference) {
          continue;
        }
        var lines = others[column] = Split(dumps[column]);
        matches.Clear();
        Match(baseLines, lines, matches, ref table);
        Align(baseLines.Length, lines.Length, matches, paired[column] = new int[baseLines.Length], insertStart[column] = new int[baseLines.Length + 1], insertCount[column] = new int[baseLines.Length + 1]);
      }

      for (var column = 0; column < dumps.Count; ++column) {
        _lines[column] = new List<string>(baseLines.Length);
      }
      for (var i = 0; i <= baseLines.Length; ++i) {
        var padding = 0;
        for (var column = 0; column < dumps.Count; ++column) {
          if (column != _reference) {
            padding = Math.Max(padding, insertCount[column][i]);
          }
        }
        for (var row = 0; row < padding; ++row) {
          for (var column = 0; column < dumps.Count; ++column) {
            _lines[column].Add(column == _reference || row >= insertCount[column][i] ? null : others[column][insertStart[column][i] + row]);
          }
        }
        if (i == baseLines.Length) {
          break;
        }
        for (var column = 0; column < dumps.Count; ++column) {
          _lines[column].Add(column == _reference ? baseLines[i] : paired[column][i] < 0 ? null : others[column][paired[column][i]]);
        }
      }
      for (var column = 0; column < dumps.Count; ++column) {
        for (var row = 0; row < RowCount; ++row) {
          if (Kind(column, row) != QuantumFrameDiffKind.Same) {
            ++_diffs[column];
          }
        }
      }
    }

    static string[] Split(string dump) => (dump ?? "").Split(LineBreaks, StringSplitOptions.None);

    /// <summary>
    /// Pairs reference lines with the other dump's lines from the matches (increasing in both): between two matches the
    /// unmatched lines of both sides are paired in order as modified lines; extra reference lines are removed, extra
    /// lines of the dump are inserted before the next reference line.
    /// </summary>
    static void Align(int baseCount, int count, List<(int A, int B)> matches, int[] paired, int[] insertStart, int[] insertCount) {
      Array.Fill(paired, -1);
      int a = 0, b = 0;
      for (var m = 0; m <= matches.Count; ++m) {
        var (endA, endB) = m < matches.Count ? matches[m] : (baseCount, count);
        var modified = Math.Min(endA - a, endB - b);
        for (var k = 0; k < modified; ++k) {
          paired[a + k] = b + k;
        }
        insertStart[endA] = b + modified;
        insertCount[endA] = endB - b - modified;
        if (m < matches.Count) {
          paired[endA] = endB;
        }
        a = endA + 1;
        b = endB + 1;
      }
    }

    /// <summary>Appends the matched line pairs of <paramref name="x"/> and <paramref name="y"/>, increasing in both.</summary>
    static void Match(string[] x, string[] y, List<(int A, int B)> matches, ref ushort[,] table) {
      int lowerX = 0, lowerY = 0, upperX = x.Length, upperY = y.Length;
      while (lowerX < upperX && lowerY < upperY && string.Equals(x[lowerX], y[lowerY], StringComparison.Ordinal)) {
        matches.Add((lowerX++, lowerY++));
      }
      while (lowerX < upperX && lowerY < upperY && string.Equals(x[upperX - 1], y[upperY - 1], StringComparison.Ordinal)) {
        --upperX;
        --upperY;
      }
      for (int x0 = lowerX, y0 = lowerY; x0 < upperX && y0 < upperY;) {
        var x1 = Math.Min(upperX, x0 + MaxSlice);
        var y1 = Math.Min(upperY, y0 + MaxSlice);
        MatchSlice(x, x0, x1, y, y0, y1, matches, ref table);
        x0 = x1;
        y0 = y1;
      }
      for (int i = upperX, j = upperY; i < x.Length; ++i, ++j) {
        matches.Add((i, j));
      }
    }

    /// <summary>The longest common subsequence of <c>x[x0..x1)</c> and <c>y[y0..y1)</c>, appended in order.</summary>
    static void MatchSlice(string[] x, int x0, int x1, string[] y, int y0, int y1, List<(int A, int B)> matches, ref ushort[,] table) {
      int nx = x1 - x0, ny = y1 - y0;
      if (table == null || table.GetLength(0) <= nx || table.GetLength(1) <= ny) {
        table = new ushort[Math.Max(nx, table?.GetLength(0) - 1 ?? 0) + 1, Math.Max(ny, table?.GetLength(1) - 1 ?? 0) + 1];
      }
      for (var i = 0; i <= nx; ++i) {
        table[i, 0] = 0;
      }
      for (var j = 0; j <= ny; ++j) {
        table[0, j] = 0;
      }
      for (var i = 1; i <= nx; ++i) {
        for (var j = 1; j <= ny; ++j) {
          table[i, j] = string.Equals(x[x0 + i - 1], y[y0 + j - 1], StringComparison.Ordinal)
            ? (ushort)(table[i - 1, j - 1] + 1)
            : Math.Max(table[i - 1, j], table[i, j - 1]);
        }
      }
      var first = matches.Count;
      for (int i = nx, j = ny; i > 0 && j > 0;) {
        if (string.Equals(x[x0 + i - 1], y[y0 + j - 1], StringComparison.Ordinal)) {
          matches.Add((x0 + --i, y0 + --j));
        } else if (table[i - 1, j] >= table[i, j - 1]) {
          --i;
        } else {
          --j;
        }
      }
      matches.Reverse(first, matches.Count - first);
    }
  }
}
#endif
