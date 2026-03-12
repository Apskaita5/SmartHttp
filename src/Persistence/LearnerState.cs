using System.Collections.Generic;

namespace A5Soft.SmartHttp.Persistence
{
    /// <summary>
    /// Serialisable snapshot of <see cref="AdaptiveLearner"/>.
    /// <para>
    /// Contains both the distilled EMA values (for a fast direct restore) and
    /// the full raw observation log (for replay-based retraining when
    /// <see cref="A5Soft.SmartHttp.Options.AdaptiveLearnerOptions.EmaAlpha"/> has changed
    /// between deployments and the EMA needs to be rebuilt from scratch).
    /// </para>
    /// </summary>
    public class LearnerState
    {
        /// <summary>
        /// Per-attempt EMA trackers for requests that <em>succeeded</em> after
        /// waiting the recorded delay.
        /// <para>
        /// Key: zero-based attempt index (0 = initial request, 1 = first retry, …).
        /// Value: EMA state capturing the average delay that led to a successful
        /// outcome at that attempt position.
        /// </para>
        /// Used by <see cref="A5Soft.SmartHttp.AdaptiveLearner.GetSuggestedDelay"/>
        /// as the lower bound for a recommended wait: we want to wait at least as
        /// long as what has historically worked.
        /// </summary>
        public Dictionary<int, EmaState> SuccessEma { get; set; } = new Dictionary<int, EmaState>();

        /// <summary>
        /// Per-attempt EMA trackers for requests that <em>failed</em> even after
        /// the recorded delay was applied — meaning that delay was not long enough.
        /// <para>
        /// Key: zero-based attempt index.
        /// Value: EMA state capturing the average delay that still resulted in a
        /// retryable error response.
        /// </para>
        /// When both <see cref="SuccessEma"/> and <see cref="FailureEma"/> exist for
        /// the same attempt index, the learner blends them to find a delay that is
        /// above the failure zone and at or above the success baseline.
        /// </summary>
        public Dictionary<int, EmaState> FailureEma { get; set; } = new Dictionary<int, EmaState>();

        /// <summary>
        /// The most recent delay value (in milliseconds) actually used for each
        /// attempt index, keyed by attempt number.
        /// <para>
        /// Persisted so that if a request was in-flight at process shutdown and its
        /// outcome is recorded after a restart, the delay can still be attributed to
        /// the correct EMA bucket when
        /// <see cref="A5Soft.SmartHttp.AdaptiveLearner.RecordOutcome"/> is called.
        /// </para>
        /// </summary>
        public Dictionary<int, double> LastUsedDelayMs { get; set; } = new Dictionary<int, double>();

        /// <summary>
        /// Complete bounded ring-buffer of every individual delay→outcome observation
        /// recorded since the policy was initialised (or since the buffer last rotated
        /// due to reaching <see cref="A5Soft.SmartHttp.Options.AdaptiveLearnerOptions.MaxObservations"/>).
        /// <para>
        /// This log serves two purposes:
        /// <list type="number">
        ///   <item>
        ///     <term>Audit trail</term>
        ///     <description>
        ///       Enables offline analysis of which delays worked at which attempt
        ///       positions, and which status codes were associated with failures.
        ///       For SQLite persistence the rows are also queryable directly in the
        ///       <c>delay_observations</c> table.
        ///     </description>
        ///   </item>
        ///   <item>
        ///     <term>EMA replay</term>
        ///     <description>
        ///       If <see cref="A5Soft.SmartHttp.Options.AdaptiveLearnerOptions.EmaAlpha"/> is
        ///       changed between deployments, call
        ///       <see cref="A5Soft.SmartHttp.AdaptiveLearner.ReplayFromObservations"/>
        ///       to rebuild the EMA tables from scratch using the new smoothing factor
        ///       rather than inheriting values computed with the old one.
        ///     </description>
        ///   </item>
        /// </list>
        /// </para>
        /// </summary>
        public List<DelayObservation> Observations { get; set; } = new List<DelayObservation>();
    }
}
