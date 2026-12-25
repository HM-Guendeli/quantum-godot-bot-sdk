namespace Quantum {
  using System;
  using System.Collections.Generic;

  /// <summary>
  /// The predicted ticks the <see cref="EntityViewManager"/>'s views interpolate between and measure their misprediction
  /// with, the predicted half of Unity's <c>QuantumEntityViewTransformHistory</c> (Quantum 3.1 <c>c2dee6d5</c>; there is
  /// no snapshot interpolation here, so no verified half). Per registered view it keeps two entries, recorded from the
  /// session's frame callbacks of the observed game:
  /// <list type="bullet">
  /// <item><b>Previous:</b> the tick the newest predicted tick advanced from, written on
  /// <see cref="CallbackCopyPreviousPredicted"/>, which runs once per session update right before the last predicted
  /// tick is simulated. The view interpolates from it to the predicted frame.</item>
  /// <item><b>Corrected:</b> the latest version of the tick the previous update showed, re-simulated or verified,
  /// written on <see cref="CallbackCopyPreviousUpdatePredicted"/> (the last call of an update wins). The view compares
  /// it with what it showed: the difference is its misprediction.</item>
  /// </list>
  /// A view reads only the tick it asks for, so an entry of another tick reads as missing. Unity keeps a ring of four
  /// previous ticks; one entry holds the same, as one tick is written per update and read until the next. A view
  /// registers in its manager's view update and leaves when it is despawned; the entry arrays grow by doubling and are
  /// never shrunk, so recording allocates nothing. Main thread, inside <c>Service()</c>.
  /// </summary>
  internal sealed class EntityViewTransformHistory {
    /// <summary>The slots the arrays get on the first registration.</summary>
    const int InitialSlots = 32;

    readonly List<QuantumEntityView> _views = new();
    EntityViewTransformData[] _previous = Array.Empty<EntityViewTransformData>();
    EntityViewTransformData[] _corrected = Array.Empty<EntityViewTransformData>();

    /// <summary>The registered views.</summary>
    public int Count => _views.Count;

    /// <summary>
    /// Registers <paramref name="view"/> when <paramref name="wanted"/> and unregisters it otherwise; polled in every
    /// view update, so <see cref="QuantumEntityView.Interpolate"/> may change at run time. A new registration has no
    /// entries: the view's first update shows the predicted tick as it is.
    /// </summary>
    public void Sync(QuantumEntityView view, bool wanted) {
      if (!wanted) {
        Unregister(view);
        return;
      }
      if (view.HistorySlot >= 0) {
        return;
      }
      var slot = _views.Count;
      if (slot == _previous.Length) {
        var slots = Math.Max(InitialSlots, slot * 2);
        Array.Resize(ref _previous, slots);
        Array.Resize(ref _corrected, slots);
      }
      _previous[slot] = default;
      _corrected[slot] = default;
      view.HistorySlot = slot;
      _views.Add(view);
    }

    /// <summary>Unregisters <paramref name="view"/>, also one freed by game code. O(1): the last view takes its slot.</summary>
    public void Unregister(QuantumEntityView view) {
      var slot = view.HistorySlot;
      if (slot < 0) {
        return;
      }
      var last = _views.Count - 1;
      if (slot != last) {
        var moved = _views[last];
        _views[slot] = moved;
        moved.HistorySlot = slot;
        _previous[slot] = _previous[last];
        _corrected[slot] = _corrected[last];
      }
      _previous[last] = default;
      _corrected[last] = default;
      _views.RemoveAt(last);
      view.HistorySlot = -1;
    }

    /// <summary>Unregisters every view, when the manager releases its game.</summary>
    public void Clear() {
      foreach (var view in _views) {
        view.HistorySlot = -1;
      }
      Array.Clear(_previous, 0, _views.Count);
      Array.Clear(_corrected, 0, _views.Count);
      _views.Clear();
    }

    /// <summary>
    /// Drops every recorded tick and keeps the registrations, when the ticks start over: the manager switched games or
    /// the game resynced (Unity's <c>ResetTo</c>).
    /// </summary>
    public void Reset() {
      Array.Clear(_previous, 0, _views.Count);
      Array.Clear(_corrected, 0, _views.Count);
    }

    /// <summary>Records the tick the last predicted tick of this update advances from (<see cref="CallbackCopyPreviousPredicted"/>).</summary>
    public void RecordPrevious(Frame frame) {
      Record(_previous, frame);
    }

    /// <summary>Records the latest version of the tick the previous update showed (<see cref="CallbackCopyPreviousUpdatePredicted"/>).</summary>
    public void RecordCorrected(Frame frame) {
      Record(_corrected, frame);
    }

    /// <summary>The previous tick <paramref name="tick"/> of <paramref name="view"/>, if it was recorded and the entity had its transform.</summary>
    public bool TryGetPrevious(QuantumEntityView view, int tick, out EntityViewTransformData entry) {
      return TryGet(_previous, view, tick, out entry);
    }

    /// <summary>The corrected version of <paramref name="view"/>'s tick <paramref name="tick"/>, if it was recorded and the entity had its transform.</summary>
    public bool TryGetCorrected(QuantumEntityView view, int tick, out EntityViewTransformData entry) {
      return TryGet(_corrected, view, tick, out entry);
    }

    void Record(EntityViewTransformData[] entries, Frame frame) {
      for (var i = 0; i < _views.Count; ++i) {
        var view = _views[i];
        entries[i] = EntityViewTransformData.Read(frame, view.EntityRef, view.Shows2D);
      }
    }

    static bool TryGet(EntityViewTransformData[] entries, QuantumEntityView view, int tick, out EntityViewTransformData entry) {
      var slot = view.HistorySlot;
      if (slot < 0) {
        entry = default;
        return false;
      }
      entry = entries[slot];
      return entry.IsValid && entry.Tick == tick;
    }
  }
}
