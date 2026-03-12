using System;

namespace A5Soft.SmartHttp.Persistence
{
    /// <summary>
    /// A single data point pairing a delay duration with the outcome of the HTTP
    /// attempt that followed it. Stored in <see cref="LearnerState.Observations"/>
    /// as the raw training data that drives the adaptive learning algorithm.
    /// </summary>
    public class DelayObservation
    {
        /// <summary>
        /// Zero-based index of the retry attempt this observation belongs to.
        /// 0 = initial request, 1 = first retry, 2 = second retry, and so on.
        /// Observations are bucketed by attempt when computing per-attempt EMA values
        /// because the optimal wait time typically differs across attempt positions
        /// (e.g. a 429 after the first try may need less back-off than after the fourth).
        /// </summary>
        public int Attempt { get; set; }

        /// <summary>
        /// The actual delay in milliseconds that was waited before this attempt,
        /// as calculated by <see cref="A5Soft.SmartHttp.AdaptiveRetryPolicy"/> and
        /// registered via <see cref="A5Soft.SmartHttp.AdaptiveLearner.TrackDelayUsed"/>.
        /// This is the value that is fed into the appropriate EMA tracker when the
        /// outcome of the following attempt becomes known.
        /// </summary>
        public double DelayMs { get; set; }

        /// <summary>
        /// <see langword="true"/> if the HTTP attempt that followed this delay
        /// received a non-retryable (successful) response;
        /// <see langword="false"/> if the response was still retryable (e.g. 429, 500)
        /// or a transport-level exception was thrown.
        /// Determines which EMA table — <see cref="LearnerState.SuccessEma"/> or
        /// <see cref="LearnerState.FailureEma"/> — this observation is applied to.
        /// </summary>
        public bool Succeeded { get; set; }

        /// <summary>
        /// HTTP status code returned by the server for the attempt that followed
        /// this delay, if any.
        /// <see langword="null"/> when the attempt threw a transport-level exception
        /// rather than receiving an HTTP response.
        /// Stored for offline analysis — for example, to determine whether 429
        /// (rate-limit) and 500 (server error) responses benefit from different
        /// delay strategies at the same attempt position.
        /// </summary>
        public int? StatusCode { get; set; }

        /// <summary>
        /// UTC timestamp at which this observation was appended to the log.
        /// Useful for filtering observations by recency during offline analysis
        /// or for pruning very old data points when replaying the observation log.
        /// </summary>
        public DateTimeOffset ObservedAt { get; set; }
    }
}
