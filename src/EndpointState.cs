using A5Soft.SmartHttp.Options;

namespace A5Soft.SmartHttp
{
    // ═══════════════════════════════════════════════════════════════════════════
    //  EndpointState  —  per-path learner + stats + 500-only circuit breaker
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Groups the stateful subsystems maintained independently for each discovered
    /// endpoint path: an <see cref="AdaptiveLearner"/> (delay optimisation),
    /// <see cref="RetryStatistics"/> (metrics), and a <see cref="CircuitBreaker"/>
    /// that trips <em>only</em> on HTTP 500.
    /// <para>
    /// The 500-specific breaker isolates broken handler logic or a failing
    /// per-endpoint downstream dependency without affecting other paths on the
    /// same host. Host-wide failures (429, 502–504, transport) are handled by the
    /// separate <see cref="HostState.CircuitBreaker"/>.
    /// </para>
    /// </summary>
    internal sealed class EndpointState
    {
        /// <summary>Adaptive delay learner for this specific endpoint path.</summary>
        public AdaptiveLearner Learner { get; }

        /// <summary>Request metrics (lifetime counters + sliding window) for this endpoint path.</summary>
        public RetryStatistics Stats { get; }

        /// <summary>
        /// Circuit breaker that trips on HTTP 500 only. Host-wide failures are
        /// handled by <see cref="HostState.CircuitBreaker"/>.
        /// </summary>
        public CircuitBreaker CircuitBreaker { get; }

        /// <summary>
        /// Initialises all three subsystems using the supplied options.
        /// </summary>
        public EndpointState(RetryPolicyOptions options)
        {
            Learner = new AdaptiveLearner(options.LearnerOptions);
            Stats = new RetryStatistics(options.StatisticsWindowSize);
            CircuitBreaker = new CircuitBreaker(options.CircuitBreakerOptions);
        }
    }
}
