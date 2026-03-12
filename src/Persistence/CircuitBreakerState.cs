using System;

namespace A5Soft.SmartHttp.Persistence
{
    /// <summary>
    /// Serialisable snapshot of <see cref="CircuitBreaker"/>.
    /// <para>
    /// Persisting circuit-breaker state prevents a naive reset to <c>Closed</c>
    /// after a process restart when the downstream service is still unhealthy.
    /// On load, if the circuit was <c>Open</c> and the configured open-duration
    /// has already elapsed since the snapshot was taken, the circuit is restored
    /// as <c>HalfOpen</c> so that exactly one probe request is allowed through
    /// to confirm whether the service has recovered before full traffic resumes.
    /// </para>
    /// </summary>
    public class CircuitBreakerState
    {
        /// <summary>
        /// Number of consecutive failures recorded since the circuit was last closed.
        /// When this value reaches
        /// <see cref="Options.CircuitBreakerOptions.FailureThreshold"/> the
        /// circuit transitions to <c>Open</c>.
        /// Reset to 0 upon any successful response.
        /// </summary>
        public int FailureCount { get; set; }

        /// <summary>
        /// String name of the circuit's state at the time this snapshot was taken.
        /// Valid values are <c>"Closed"</c>, <c>"Open"</c>, and <c>"HalfOpen"</c>,
        /// matching the members of <see cref="CircuitBreakerStateEnum"/>.
        /// A plain string is used instead of the enum to keep the JSON
        /// human-readable and forward-compatible with potential future enum renames.
        /// </summary>
        public string State { get; set; } = "Closed";

        /// <summary>
        /// UTC timestamp at which the circuit entered the <c>Open</c> state, or
        /// <see langword="null"/> if the circuit is currently <c>Closed</c> or
        /// <c>HalfOpen</c> (and was never opened in this session).
        /// Used on load to calculate how much of
        /// <see cref="Options.CircuitBreakerOptions.OpenDuration"/> has already
        /// elapsed so the correct post-restart state (<c>Open</c> or <c>HalfOpen</c>)
        /// can be derived without starting the open-duration timer from zero.
        /// </summary>
        public DateTimeOffset? OpenedAt { get; set; }
    }
}
