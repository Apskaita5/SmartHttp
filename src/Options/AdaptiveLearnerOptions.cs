namespace A5Soft.SmartHttp.Options
{
    /// <summary>Configuration for <see cref="AdaptiveLearner"/>.</summary>
    public class AdaptiveLearnerOptions
    {
        /// <summary>
        /// EMA smoothing factor α ∈ (0, 1). Higher = more reactive. Default: 0.3.
        /// </summary>
        public double EmaAlpha { get; set; } = 0.3;

        /// <summary>
        /// Multiplier on the failure EMA when no success data exists. Default: 1.5.
        /// </summary>
        public double FailurePenaltyMultiplier { get; set; } = 1.5;

        /// <summary>
        /// Absolute floor for suggested delays in milliseconds. Default: 100 ms.
        /// </summary>
        public double MinSuggestedDelayMs { get; set; } = 100;

        /// <summary>
        /// Maximum raw observations per endpoint retained in memory and persisted.
        /// Oldest entries are evicted FIFO. Default: 10 000.
        /// </summary>
        public int MaxObservations { get; set; } = 10_000;
    }
}