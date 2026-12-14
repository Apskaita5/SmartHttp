using System;

namespace A5Soft.Http.Diagnostics.Throttling
{
    /// <summary>
    /// An adjustment of a throttle key returned by an <see cref="IHttpThrottleAdvisor"/>.
    /// </summary>
    public sealed class HttpThrottleAdvice
    {
        /// <summary>
        /// No adjustment.
        /// </summary>
        public static readonly HttpThrottleAdvice None = new HttpThrottleAdvice();


        /// <summary>
        /// Creates a new adjustment.
        /// </summary>
        /// <param name="pauseFor">pause the key for this time, counted from now; a pause is only ever extended</param>
        /// <param name="ratePerSecond">a temporary rate for the key (at most the rule's rate, if it has one)</param>
        /// <param name="rateValidFor">how long the temporary rate applies; null - until the next temporary rate
        /// or until the key is dropped after being idle</param>
        public HttpThrottleAdvice(TimeSpan? pauseFor = null, double? ratePerSecond = null, TimeSpan? rateValidFor = null)
        {
            if (ratePerSecond.HasValue && (double.IsNaN(ratePerSecond.Value) || ratePerSecond.Value <= 0))
                throw new ArgumentOutOfRangeException(nameof(ratePerSecond), "Must be greater than 0.");

            PauseFor = pauseFor.HasValue && pauseFor.Value > TimeSpan.Zero ? pauseFor : null;
            RatePerSecond = ratePerSecond;
            RateValidFor = rateValidFor.HasValue && rateValidFor.Value > TimeSpan.Zero ? rateValidFor : null;
        }


        /// <summary>
        /// Pause the key for this time, counted from now.
        /// </summary>
        public TimeSpan? PauseFor { get; }

        /// <summary>
        /// A temporary rate for the key.
        /// </summary>
        public double? RatePerSecond { get; }

        /// <summary>
        /// How long the temporary rate applies.
        /// </summary>
        public TimeSpan? RateValidFor { get; }

        /// <summary>
        /// Whether the advice changes nothing.
        /// </summary>
        public bool IsNone => !PauseFor.HasValue && !RatePerSecond.HasValue;
    }
}
