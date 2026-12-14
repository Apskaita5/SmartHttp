using System;

namespace A5Soft.Http.Diagnostics.Throttling
{
    /// <summary>
    /// Why the throttle rejected a request and how long it would have had to wait.
    /// </summary>
    public sealed class HttpThrottleEstimate
    {
        internal HttpThrottleEstimate(TimeSpan lowerBound, TimeSpan? expected, string reason, TimeSpan waited)
        {
            LowerBound = lowerBound;
            Expected = expected;
            Reason = reason;
            Waited = waited;
        }


        /// <summary>
        /// The earliest the request could have been admitted, counted from the rejection (certain:
        /// from the pause, the rate and the spacing).
        /// </summary>
        public TimeSpan LowerBound { get; }

        /// <summary>
        /// The expected wait including concurrency, counted from the rejection
        /// (only in the <see cref="HttpThrottleRejectMode.WhenLikely"/> mode).
        /// </summary>
        public TimeSpan? Expected { get; }

        /// <summary>
        /// What held the request back: "pause", "rate", "spacing" or "concurrency", with an explanation.
        /// </summary>
        public string Reason { get; }

        /// <summary>
        /// How long the request had waited in the queue before it was rejected.
        /// </summary>
        public TimeSpan Waited { get; }
    }
}
