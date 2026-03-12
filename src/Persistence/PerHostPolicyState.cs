namespace A5Soft.SmartHttp.Persistence
{
    /// <summary>
    /// Serialisable state for a single origin host: just the host-level circuit
    /// breaker that guards against 429 / gateway errors / transport failures.
    /// </summary>
    public class PerHostPolicyState
    {
        /// <summary>Circuit-breaker snapshot for this host.</summary>
        public CircuitBreakerState CircuitBreaker { get; set; } = new CircuitBreakerState();
    }
}
