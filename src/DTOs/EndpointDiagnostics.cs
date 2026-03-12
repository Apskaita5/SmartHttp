namespace A5Soft.SmartHttp.DTOs
{
    /// <summary>
    /// Aggregated diagnostics for a single endpoint path (500-only circuit breaker,
    /// learner EMA state, request statistics), returned as part of
    /// <see cref="PolicyDiagnostics"/>.
    /// </summary>
    public class EndpointDiagnostics
    {
        /// <summary>Request statistics for this path.</summary>
        public RetrySnapshot Statistics { get; set; } = new RetrySnapshot();

        /// <summary>Learner EMA state for this path.</summary>
        public LearnerSnapshot LearnerData { get; set; } = new LearnerSnapshot();

        /// <summary>Path-level (500-only) circuit-breaker state.</summary>
        public CircuitBreakerStateEnum CircuitState { get; set; }
    }
}