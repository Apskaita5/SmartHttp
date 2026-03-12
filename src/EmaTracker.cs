using A5Soft.SmartHttp.Persistence;
using System;
using System.Collections.Concurrent;

namespace A5Soft.SmartHttp
{
    // ═══════════════════════════════════════════════════════════════════════════
    //  EmaTracker
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Computes and maintains an Exponential Moving Average (EMA) over a stream
    /// of scalar samples, such as observed retry-delay durations in milliseconds.
    /// <para>
    /// The update formula is: <c>EMA = α × newSample + (1 − α) × previousEMA</c>
    /// where α (<see cref="Options.AdaptiveLearnerOptions.EmaAlpha"/>) controls how
    /// quickly the average reacts to new data. Higher α = more reactive;
    /// lower α = smoother but slower to adapt.
    /// </para>
    /// <para>
    /// Not thread-safe on its own; callers are responsible for external
    /// synchronisation (e.g. via the <see cref="ConcurrentDictionary{TKey,TValue}"/>
    /// in <see cref="AdaptiveLearner"/>).
    /// </para>
    /// </summary>
    public class EmaTracker
    {
        /// <summary>Smoothing factor α ∈ (0, 1).</summary>
        private readonly double _alpha;

        /// <summary>
        /// Current EMA in milliseconds, or <see langword="null"/> before the first
        /// sample so we can distinguish an empty tracker from a zero-value one.
        /// </summary>
        private double? _value;

        /// <summary>
        /// Total samples fed in. Persisted alongside <see cref="_value"/> so that a
        /// zero <see cref="_value"/> round-tripped through storage is not mistaken
        /// for an uninitialised tracker.
        /// </summary>
        private long _sampleCount;

        /// <summary>
        /// Computes and maintains an Exponential Moving Average (EMA) over a stream
        /// of scalar samples, such as observed retry-delay durations in milliseconds.
        /// </summary>
        /// <param name="alpha">Smoothing factor α ∈ (0, 1). Typical starting value: 0.3.</param>
        public EmaTracker(double alpha) => _alpha = alpha;

        /// <summary>Current EMA value in milliseconds; 0 before the first sample.</summary>
        public double Current => _value ?? 0;

        /// <summary>
        /// <see langword="true"/> once at least one sample has been recorded.
        /// </summary>
        public bool HasValue => _value.HasValue;

        /// <summary>
        /// Incorporates <paramref name="newValue"/> into the running EMA.
        /// First call seeds the average directly; subsequent calls apply smoothing.
        /// </summary>
        public void Update(double newValue)
        {
            _value = _value.HasValue
                ? _alpha * newValue + (1 - _alpha) * _value.Value
                : newValue;
            _sampleCount++;
        }

        /// <summary>Produces a serialisable snapshot for persistence.</summary>
        public EmaState ExportState() => new EmaState()
        {
            Current = _value ?? 0,
            SampleCount = _sampleCount,
            LastUpdatedAt = DateTimeOffset.UtcNow
        };

        /// <summary>
        /// Restores from a persisted snapshot. Treats a zero <see cref="EmaState.SampleCount"/>
        /// as an uninitialised tracker and leaves <see cref="_value"/> null.
        /// </summary>
        public void ImportState(EmaState s)
        {
            _value = s.SampleCount > 0 ? (double?)s.Current : null;
            _sampleCount = s.SampleCount;
        }
    }
}
