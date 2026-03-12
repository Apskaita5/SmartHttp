using A5Soft.SmartHttp.DTOs;
using A5Soft.SmartHttp.Options;
using A5Soft.SmartHttp.Persistence;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace A5Soft.SmartHttp
{
    // ═══════════════════════════════════════════════════════════════════════════
    //  AdaptiveLearner
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Learns optimal retry wait-times by maintaining two per-attempt
    /// <see cref="EmaTracker"/> tables: one for delays that preceded a
    /// <em>successful</em> response and one for delays that still resulted in a
    /// <em>retryable failure</em>.
    /// <para>
    /// <see cref="GetSuggestedDelay"/> blends both tables to recommend the minimum
    /// wait that reliably leads to a successful response at each attempt position.
    /// </para>
    /// <para>
    /// All public methods are thread-safe.
    /// </para>
    /// </summary>
    public class AdaptiveLearner
    {
        private readonly AdaptiveLearnerOptions _options;

        /// <summary>Per-attempt EMA of delays that preceded a success. Key = attempt index.</summary>
        private readonly ConcurrentDictionary<int, EmaTracker> _successDelays = new ConcurrentDictionary<int, EmaTracker>();

        /// <summary>Per-attempt EMA of delays that still resulted in a retryable failure.</summary>
        private readonly ConcurrentDictionary<int, EmaTracker> _failureDelays = new ConcurrentDictionary<int, EmaTracker>();

        /// <summary>
        /// Most recent delay used for each attempt index. Written by
        /// <see cref="TrackDelayUsed"/> before sleeping; read by
        /// <see cref="RecordOutcome"/> after the attempt to attribute the delay
        /// to the correct EMA bucket.
        /// </summary>
        private readonly ConcurrentDictionary<int, double> _lastUsedDelayMs = new ConcurrentDictionary<int, double>();

        /// <summary>
        /// Bounded ring-buffer of every delay→outcome pair. Used as an audit trail
        /// and as raw training data for <see cref="ReplayFromObservations"/>.
        /// </summary>
        private readonly List<DelayObservation> _observations = new List<DelayObservation>();
        private readonly object _obsLock = new object();

        /// <summary>
        /// Learns optimal retry wait-times by maintaining two per-attempt
        /// <see cref="EmaTracker"/> tables: one for delays that preceded a
        /// <em>successful</em> response and one for delays that still resulted in a
        /// <em>retryable failure</em>.
        /// </summary>
        /// <param name="options">Tuning options (alpha, penalty multiplier, observation cap).</param>
        public AdaptiveLearner(AdaptiveLearnerOptions options) => _options = options;

        // ── core API ──────────────────────────────────────────────────────────

        /// <summary>
        /// Records the outcome of an attempt and updates the appropriate EMA.
        /// Silently returns if <see cref="TrackDelayUsed"/> was never called for
        /// this <paramref name="attempt"/> (e.g. attempt 0 that needs no prior delay).
        /// </summary>
        public void RecordOutcome(int attempt, bool succeeded, HttpStatusCode? statusCode)
        {
            if (!_lastUsedDelayMs.TryGetValue(attempt, out var delayMs)) return;

            if (succeeded)
                _successDelays.GetOrAdd(attempt, _ => new EmaTracker(_options.EmaAlpha))
                              .Update(delayMs);
            else
                _failureDelays.GetOrAdd(attempt, _ => new EmaTracker(_options.EmaAlpha))
                              .Update(delayMs);

            AppendObservation(attempt, delayMs, succeeded, statusCode);
        }

        /// <summary>
        /// Registers the delay that is about to be waited before
        /// <paramref name="attempt"/>. Must be called before the sleep so that
        /// <see cref="RecordOutcome"/> can retrieve the value.
        /// </summary>
        public void TrackDelayUsed(int attempt, TimeSpan delay)
            => _lastUsedDelayMs[attempt] = delay.TotalMilliseconds;

        /// <summary>
        /// Returns a suggested delay for the next attempt at position
        /// <paramref name="attempt"/>, or <see langword="null"/> if insufficient
        /// data exists. See class summary for the blending logic.
        /// </summary>
        public TimeSpan? GetSuggestedDelay(int attempt, HttpStatusCode? statusCode)
        {
            var hasSuccess = _successDelays.TryGetValue(attempt, out var successEma);
            var hasFailure = _failureDelays.TryGetValue(attempt, out var failureEma);
            if (!hasSuccess && !hasFailure) return null;

            double suggested;
            if (hasSuccess && hasFailure)
            {
                var s = successEma!.Current;
                var f = failureEma!.Current;
                // Blend: average of success EMA and 110% of max(s, f).
                suggested = (s + Math.Max(s, f) * 1.1) / 2.0;
            }
            else if (hasSuccess)
                suggested = successEma!.Current * 1.05;  // 5% safety margin above known-good
            else
                suggested = failureEma!.Current * _options.FailurePenaltyMultiplier;

            return TimeSpan.FromMilliseconds(
                Math.Max(suggested, _options.MinSuggestedDelayMs));
        }

        // ── observation log ───────────────────────────────────────────────────

        private void AppendObservation(int attempt, double delayMs, bool succeeded,
            HttpStatusCode? statusCode)
        {
            lock (_obsLock)
            {
                _observations.Add(new DelayObservation
                {
                    Attempt = attempt,
                    DelayMs = delayMs,
                    Succeeded = succeeded,
                    StatusCode = statusCode.HasValue ? (int?)statusCode.Value : null,
                    ObservedAt = DateTimeOffset.UtcNow
                });
                while (_observations.Count > _options.MaxObservations)
                    _observations.RemoveAt(0);
            }
        }

        // ── persistence ───────────────────────────────────────────────────────

        /// <summary>Exports EMA tables and the full observation log for persistence.</summary>
        public LearnerState ExportState()
        {
            lock (_obsLock)
            {
                return new LearnerState
                {
                    SuccessEma = _successDelays.ToDictionary(kv => kv.Key, kv => kv.Value.ExportState()),
                    FailureEma = _failureDelays.ToDictionary(kv => kv.Key, kv => kv.Value.ExportState()),
                    LastUsedDelayMs = new Dictionary<int, double>(_lastUsedDelayMs),
                    Observations = _observations.ToList()
                };
            }
        }

        /// <summary>
        /// Fast restore: trusts the stored EMA values directly.
        /// Use <see cref="ReplayFromObservations"/> if
        /// <see cref="AdaptiveLearnerOptions.EmaAlpha"/> changed between deployments.
        /// </summary>
        public void ImportState(LearnerState s)
        {
            foreach (var (attempt, emaState) in s.SuccessEma)
                _successDelays.GetOrAdd(attempt, _ => new EmaTracker(_options.EmaAlpha))
                              .ImportState(emaState);

            foreach (var (attempt, emaState) in s.FailureEma)
                _failureDelays.GetOrAdd(attempt, _ => new EmaTracker(_options.EmaAlpha))
                              .ImportState(emaState);

            foreach (var (attempt, delay) in s.LastUsedDelayMs)
                _lastUsedDelayMs[attempt] = delay;

            lock (_obsLock)
            {
                _observations.Clear();
                _observations.AddRange(s.Observations);
            }
        }

        /// <summary>
        /// Alternative restore: rebuilds EMA by replaying every stored observation
        /// through the current <see cref="AdaptiveLearnerOptions.EmaAlpha"/>.
        /// Slower than <see cref="ImportState"/> but produces EMA values that are
        /// consistent with a changed alpha.
        /// </summary>
        public void ReplayFromObservations(LearnerState s)
        {
            _successDelays.Clear();
            _failureDelays.Clear();

            lock (_obsLock)
            {
                _observations.Clear();
                _observations.AddRange(s.Observations);
            }

            foreach (var obs in s.Observations)
            {
                _lastUsedDelayMs[obs.Attempt] = obs.DelayMs;
                var dict = obs.Succeeded ? _successDelays : _failureDelays;
                dict.GetOrAdd(obs.Attempt, _ => new EmaTracker(_options.EmaAlpha))
                    .Update(obs.DelayMs);
            }
        }

        /// <summary>Returns a diagnostic snapshot of all per-attempt EMA values.</summary>
        public LearnerSnapshot GetSnapshot() => new LearnerSnapshot()
        {
            AttemptData = _successDelays.Keys.Union(_failureDelays.Keys)
                .ToDictionary(k => k, k => new AttemptData
                {
                    SuccessEmaMs = _successDelays.TryGetValue(k, out var s) ? (double?)s.Current : null,
                    FailureEmaMs = _failureDelays.TryGetValue(k, out var f) ? (double?)f.Current : null,
                    SuggestedDelayMs = GetSuggestedDelay(k, null)?.TotalMilliseconds
                })
        };
    }
}
