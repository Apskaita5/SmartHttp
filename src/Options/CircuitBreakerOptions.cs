using System;

namespace A5Soft.SmartHttp.Options
{
    /// <summary>Configuration for <see cref="CircuitBreaker"/>.</summary>
    public class CircuitBreakerOptions
    {
        /// <summary>
        /// Consecutive failures before the circuit trips to Open. Default: 5.
        /// </summary>
        public int FailureThreshold { get; set; } = 5;

        /// <summary>
        /// How long the circuit stays Open before allowing a single probe. Default: 30 s.
        /// </summary>
        public TimeSpan OpenDuration { get; set; } = TimeSpan.FromSeconds(30);
    }
}