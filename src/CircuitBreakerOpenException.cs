using System;

namespace A5Soft.SmartHttp
{
    /// <summary>
    /// Thrown when an endpoint's <see cref="CircuitBreaker"/> is Open.
    /// No HTTP call is made.
    /// </summary>
    public class CircuitBreakerOpenException : Exception
    {
        /// <summary>
        /// Thrown when an endpoint's <see cref="CircuitBreaker"/> is Open.
        /// No HTTP call is made.
        /// </summary>
        /// <param name="msg">Message including the earliest time the circuit will probe.</param>
        public CircuitBreakerOpenException(string msg) : base(msg) { }
    }
}
