using A5Soft.SmartHttp.Options;
using System.Net.Http;

namespace A5Soft.SmartHttp
{
    // ═══════════════════════════════════════════════════════════════════════════
    //  HostState  —  host-level circuit breaker (429 / gateway errors / transport)
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Holds the single stateful subsystem maintained at the <em>host</em> level:
    /// a <see cref="CircuitBreaker"/> that trips when the server signals it is
    /// overloaded or unreachable, regardless of which path was being requested.
    /// <para>
    /// Status codes routed to this breaker: 429, 502, 503, 504, and all
    /// transport-level <see cref="HttpRequestException"/>s.
    /// </para>
    /// </summary>
    internal sealed class HostState
    {
        /// <summary>
        /// Host-level circuit breaker. A trip here blocks <em>all</em> requests to
        /// this origin until the open duration elapses and a probe succeeds.
        /// </summary>
        public CircuitBreaker CircuitBreaker { get; }

        /// <summary>
        /// Holds the single stateful subsystem maintained at the <em>host</em> level:
        /// a <see cref="CircuitBreaker"/> that trips when the server signals it is
        /// overloaded or unreachable, regardless of which path was being requested.
        /// </summary>
        /// <param name="options">Options from which <see cref="CircuitBreakerOptions"/> is used.</param>
        public HostState(RetryPolicyOptions options)
            => CircuitBreaker = new CircuitBreaker(options.CircuitBreakerOptions);
    }
}
