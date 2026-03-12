namespace A5Soft.SmartHttp.Persistence
{
    /// <summary>
    /// Groups the three serialisable state snapshots for a single endpoint into one
    /// cohesive object, so the per-endpoint dictionary value is self-contained.
    /// </summary>
    public class PerEndpointPolicyState
    {
        /// <summary>
        /// Statistics snapshot (lifetime counters + sliding event window) for this endpoint.
        /// </summary>
        public StatisticsState Statistics { get; set; } = new StatisticsState();

        /// <summary>
        /// Adaptive learner snapshot (EMA tables + raw observation log) for this endpoint.
        /// </summary>
        public LearnerState Learner { get; set; } = new LearnerState();

        /// <summary>
        /// Circuit-breaker snapshot (state, failure count, open timestamp) for this endpoint.
        /// </summary>
        public CircuitBreakerState CircuitBreaker { get; set; } = new CircuitBreakerState();
    }
}
