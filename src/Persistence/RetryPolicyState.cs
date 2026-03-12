using System;
using System.Collections.Generic;

namespace A5Soft.SmartHttp.Persistence
{
    /// <summary>
    /// Root document that is serialised to storage on every save cycle.
    /// <para>
    /// Acts as the single envelope that carries the state of all three subsystems —
    /// statistics, learner, and circuit-breaker — in one atomic write. The document
    /// is versioned so that future schema changes can be detected and migrated on
    /// load without silently corrupting existing persisted data.
    /// </para>
    /// </summary>
    public class RetryPolicyState
    {
        /// <summary>
        /// Schema version of this document.
        /// Increment when making breaking changes to the persisted layout so that
        /// the load path can apply migrations or safely discard incompatible files.
        /// Currently at version 1.
        /// </summary>
        public int Version { get; set; } = 1;

        /// <summary>
        /// UTC timestamp at which this document was last written to storage.
        /// Evaluated by <see cref="PersistenceManager"/> against
        /// <see cref="PersistenceOptions.MaxStateAge"/> on startup: if the snapshot
        /// is too old it is discarded and the policy starts fresh rather than
        /// inheriting EMA values trained on stale traffic patterns.
        /// </summary>
        public DateTimeOffset SavedAt { get; set; }

        /// <summary>
        /// Snapshot of the cumulative and sliding-window request statistics.
        /// Restored into <see cref="RetryStatistics"/> on startup so
        /// that lifetime counters and the recent-event window survive process restarts.
        /// </summary>
        public StatisticsState Statistics { get; set; } = new StatisticsState();

        /// <summary>
        /// Snapshot of the adaptive learner's EMA tables and raw observation log.
        /// Restored into <see cref="AdaptiveLearner"/> on startup so
        /// that learned delay suggestions resume from where they left off rather than
        /// resetting to cold-start exponential backoff.
        /// </summary>
        public LearnerState Learner { get; set; } = new LearnerState();

        /// <summary>
        /// Snapshot of the circuit-breaker's current state, consecutive failure
        /// count, and the timestamp at which the circuit was opened (if applicable).
        /// Restoring this prevents the circuit from silently resetting to
        /// <c>Closed</c> after a crash when the downstream service is still unhealthy.
        /// </summary>
        public CircuitBreakerState CircuitBreaker { get; set; } = new CircuitBreakerState();

        /// <summary>
        /// Per-endpoint state keyed by the canonical endpoint string
        /// (<c>scheme://host[:port]/path</c>). Each entry bundles the statistics,
        /// learner, and circuit-breaker snapshots for one distinct endpoint.
        /// <para>
        /// This is the primary storage for all per-endpoint data. The top-level
        /// <see cref="Statistics"/>, <see cref="Learner"/>, and
        /// <see cref="CircuitBreaker"/> properties above are kept for backward
        /// compatibility with state files written by earlier single-endpoint versions.
        /// </para>
        /// </summary>
        public Dictionary<string, PerEndpointPolicyState> PerEndpointState { get; set; } = new Dictionary<string, PerEndpointPolicyState>();

        /// <summary>
        /// Per-host circuit-breaker state keyed by <c>scheme://host[:port]</c>.
        /// Persists the host-level breaker (429 / gateway / transport) so that a
        /// tripped host circuit survives a process restart and does not silently
        /// reset while the downstream server is still unhealthy.
        /// </summary>
        public Dictionary<string, PerHostPolicyState> PerHostState { get; set; } = new Dictionary<string, PerHostPolicyState>();
    }
}
