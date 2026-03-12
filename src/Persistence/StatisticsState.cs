using System.Collections.Generic;

namespace A5Soft.SmartHttp.Persistence
{
    /// <summary>
    /// Serialisable snapshot of <see cref="RetryStatistics"/>.
    /// Captures both lifetime counters (never reset) and the bounded sliding window
    /// of recent individual request outcome events.
    /// </summary>
    public class StatisticsState
    {
        /// <summary>
        /// Lifetime count of all requests attempted since the policy was first
        /// created (or since state was last discarded as stale). Includes both
        /// ultimately successful and ultimately failed requests.
        /// </summary>
        public long TotalRequests { get; set; }

        /// <summary>
        /// Lifetime count of requests that eventually received a non-retryable
        /// HTTP response, regardless of how many retry attempts were needed.
        /// </summary>
        public long TotalSuccesses { get; set; }

        /// <summary>
        /// Lifetime count of requests that exhausted all configured retry attempts
        /// without ever receiving a successful response.
        /// </summary>
        public long TotalFailures { get; set; }

        /// <summary>
        /// Bounded sliding window of individual request outcome events, capped to
        /// <see cref="Options.RetryPolicyOptions.StatisticsWindowSize"/> entries.
        /// Older events are evicted FIFO once the cap is reached.
        /// Used to compute recent success-rate and average attempt-count metrics
        /// without scanning the entire lifetime history.
        /// </summary>
        public List<RetryEventState> RecentEvents { get; set; } = new List<RetryEventState>();
    }
}
