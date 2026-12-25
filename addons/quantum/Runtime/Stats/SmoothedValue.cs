namespace Quantum {
  using Quantum.Core;

  /// <summary>
  /// The average, minimum and maximum of the last <c>capacity</c> samples, ported from the private
  /// <c>QuantumStats.SmoothedValue</c> of Quantum's Unity integration. The sum is kept incrementally; the minimum and
  /// maximum are recomputed only when the sample that leaves the buffer was one of them. <see cref="Push"/> allocates
  /// nothing. Main thread only.
  /// </summary>
  internal sealed class SmoothedValue {
    readonly RingBuffer<float> _ringBuffer;
    float _sum;

    /// <param name="capacity">The number of samples the values cover; at least 1.</param>
    public SmoothedValue(int capacity) {
      _ringBuffer = new RingBuffer<float>(capacity);
    }

    /// <summary>The smallest sample in the buffer; 0 before the first sample.</summary>
    public float Min { get; private set; }

    /// <summary>The largest sample in the buffer; 0 before the first sample.</summary>
    public float Max { get; private set; }

    /// <summary>The average of the samples in the buffer; 0 before the first sample.</summary>
    public float Average { get; private set; }

    /// <summary>Adds a sample; when the buffer is full, the oldest sample leaves it.</summary>
    public void Push(float value) {
      // PushFront adds at the front, so the oldest sample, the one it evicts when full, is at the back.
      var wasFull = _ringBuffer.IsFull;
      var evicted = wasFull ? _ringBuffer.PeekBack() : 0f;

      _ringBuffer.PushFront(value);

      _sum += value;
      if (wasFull) {
        _sum -= evicted;
      }
      Average = _sum / _ringBuffer.Size;

      if (_ringBuffer.Size == 1) {
        Min = value;
        Max = value;
      } else if (wasFull && (evicted == Min || evicted == Max)) {
        RecomputeMinMax();
      } else {
        if (value < Min) {
          Min = value;
        }
        if (value > Max) {
          Max = value;
        }
      }
    }

    void RecomputeMinMax() {
      var min = float.MaxValue;
      var max = float.MinValue;
      var iterator = _ringBuffer.GetIterator();
      while (iterator.MoveNext()) {
        var value = iterator.Current;
        if (value < min) {
          min = value;
        }
        if (value > max) {
          max = value;
        }
      }
      Min = min;
      Max = max;
    }
  }
}
