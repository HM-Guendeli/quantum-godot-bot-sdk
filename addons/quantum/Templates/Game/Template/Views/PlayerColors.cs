namespace Quantum {
  using Godot;

  /// <summary>How the template's views tell the players apart.</summary>
  public static class PlayerColors {
    static readonly Color[] Colors = { new Color(0.3f, 0.6f, 1f), new Color(1f, 0.55f, 0.2f) };

    /// <summary>The colour of <paramref name="player"/>; the colours repeat after two players.</summary>
    public static Color Of(PlayerRef player) {
      return Colors[(int)player % Colors.Length];
    }

    /// <summary>The label of <paramref name="player"/>: P1 for the first.</summary>
    public static string Name(PlayerRef player) {
      return $"P{(int)player + 1}";
    }
  }
}
