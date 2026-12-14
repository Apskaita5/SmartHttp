using System;

namespace A5Soft.Http.Diagnostics.Throttling
{
    /// <summary>
    /// The state of a throttle key at a point in time.
    /// </summary>
    public sealed class HttpThrottleSnapshot
    {
        internal HttpThrottleSnapshot(string key, HttpThrottleRule rule, int inFlight, int queueLength,
            double? currentRatePerSecond, DateTimeOffset? pausedUntilUtc, double averageDurationMs)
        {
            Key = key;
            Rule = rule;
            InFlight = inFlight;
            QueueLength = queueLength;
            CurrentRatePerSecond = currentRatePerSecond;
            PausedUntilUtc = pausedUntilUtc;
            AverageDurationMs = averageDurationMs;
        }


        /// <summary>
        /// The throttle key (base URL, or base URL and path template).
        /// </summary>
        public string Key { get; }

        /// <summary>
        /// The rule the key is enforced with.
        /// </summary>
        public HttpThrottleRule Rule { get; }

        /// <summary>
        /// The number of requests in flight.
        /// </summary>
        public int InFlight { get; }

        /// <summary>
        /// The number of requests waiting for admission.
        /// </summary>
        public int QueueLength { get; }

        /// <summary>
        /// The rate currently enforced (the rule's rate, or a lower temporary rate); null - no rate limit.
        /// </summary>
        public double? CurrentRatePerSecond { get; }

        /// <summary>
        /// Until when the key is paused; null - not paused.
        /// </summary>
        public DateTimeOffset? PausedUntilUtc { get; }

        /// <summary>
        /// The moving average duration of recent successful requests (0 - none yet).
        /// </summary>
        public double AverageDurationMs { get; }
    }
}
