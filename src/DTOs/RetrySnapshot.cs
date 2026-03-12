using System.Collections.Generic;

namespace A5Soft.SmartHttp.DTOs
{
    /// <summary>Point-in-time snapshot of <see cref="RetryStatistics"/>.</summary>
    public class RetrySnapshot
    {
        /// <summary>Lifetime total requests attempted.</summary>
        public long TotalRequests { get; set; }

        /// <summary>Lifetime count of ultimately successful requests.</summary>
        public long TotalSuccesses { get; set; }

        /// <summary>Lifetime count of requests that exhausted all retries.</summary>
        public long TotalFailures { get; set; }

        /// <summary>Success fraction in the recent sliding window (0.0–1.0).</summary>
        public double RecentSuccessRate { get; set; }

        /// <summary>Mean attempts-to-success in the recent sliding window.</summary>
        public double AvgAttemptsOnSuccess { get; set; }

        /// <summary>Frequency of each retryable status code in the recent window.</summary>
        public Dictionary<string, int> StatusCodeBreakdown { get; set; } = new Dictionary<string, int>();
    }
}