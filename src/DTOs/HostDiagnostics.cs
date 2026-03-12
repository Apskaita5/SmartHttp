namespace A5Soft.SmartHttp.DTOs
{
    /// <summary>
    /// Diagnostics for a single origin host (host-level circuit breaker that trips
    /// on 429 / 502 / 503 / 504 / transport errors), returned as part of
    /// <see cref="PolicyDiagnostics"/>.
    /// </summary>
    public class HostDiagnostics
    {
        /// <summary>
        /// Host-level circuit-breaker state. When <c>Open</c>, all paths on this
        /// origin are blocked.
        /// </summary>
        public CircuitBreakerStateEnum CircuitState { get; set; }
    }
}