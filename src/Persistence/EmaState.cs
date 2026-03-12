using System;

namespace A5Soft.SmartHttp.Persistence
{
    /// <summary>
    /// Serialisable snapshot of a single <see cref="A5Soft.SmartHttp.EmaTracker"/> instance.
    /// Captures enough state to resume the exponential moving average calculation
    /// exactly where it left off without replaying every historical sample.
    /// </summary>
    public class EmaState
    {
        /// <summary>
        /// Current EMA value in milliseconds at the time of the snapshot.
        /// This is the smoothed weighted average of all delay samples fed in so far,
        /// where recent samples carry more weight than older ones (controlled by
        /// <see cref="A5Soft.SmartHttp.Options.AdaptiveLearnerOptions.EmaAlpha"/>).
        /// A value of 0 with <see cref="SampleCount"/> of 0 indicates an uninitialised tracker.
        /// </summary>
        public double Current { get; set; }

        /// <summary>
        /// Total number of delay samples that have been fed into this EMA tracker.
        /// Used during import to distinguish a legitimately-zero EMA value from an
        /// uninitialised tracker: if <see cref="SampleCount"/> is 0 the tracker is
        /// treated as having no data and its <c>Current</c> value is ignored.
        /// </summary>
        public long SampleCount { get; set; }

        /// <summary>
        /// UTC timestamp of the most recent call to
        /// <see cref="A5Soft.SmartHttp.EmaTracker.Update"/> that produced this snapshot.
        /// Informational only; not used in delay calculations.
        /// </summary>
        public DateTimeOffset LastUpdatedAt { get; set; }
    }
}
