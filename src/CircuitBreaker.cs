using A5Soft.SmartHttp.Options;
using A5Soft.SmartHttp.Persistence;
using System;

namespace A5Soft.SmartHttp
{
    // ═══════════════════════════════════════════════════════════════════════════
    //  CircuitBreaker
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Three-state (Closed → Open → HalfOpen) circuit breaker that prevents
    /// requests from reaching a consistently failing downstream endpoint.
    /// All state transitions are protected by an internal lock.
    /// </summary>
    public class CircuitBreaker
    {
        private readonly CircuitBreakerOptions _options;
        private int _failureCount;
        private DateTime? _openedAt;
        private CircuitBreakerStateEnum _state = CircuitBreakerStateEnum.Closed;
        private readonly object _lock = new object();

        /// <summary>
        /// Three-state (Closed → Open → HalfOpen) circuit breaker that prevents
        /// requests from reaching a consistently failing downstream endpoint.
        /// All state transitions are protected by an internal lock.
        /// </summary>
        /// <param name="options">Failure threshold and open duration.</param>
        public CircuitBreaker(CircuitBreakerOptions options) => _options = options;

        /// <summary>Current state of the circuit (diagnostic use only).</summary>
        public CircuitBreakerStateEnum State => _state;

        /// <summary>
        /// Throws <see cref="CircuitBreakerOpenException"/> when the circuit is
        /// <c>Open</c> and the open-duration has not elapsed. Automatically
        /// transitions to <c>HalfOpen</c> once the duration expires.
        /// </summary>
        public void ThrowIfOpen()
        {
            lock (_lock)
            {
                if (_state == CircuitBreakerStateEnum.Open)
                {
                    if (DateTime.UtcNow - _openedAt > _options.OpenDuration)
                    {
                        _state = CircuitBreakerStateEnum.HalfOpen;
                        Console.WriteLine("[CircuitBreaker] Entering HALF-OPEN state.");
                    }
                    else
                    {
                        throw new CircuitBreakerOpenException(
                            $"Circuit open until {_openedAt + _options.OpenDuration:HH:mm:ss}");
                    }
                }
            }
        }

        /// <summary>Resets the failure counter; closes the circuit if it was HalfOpen.</summary>
        public void RecordSuccess()
        {
            lock (_lock)
            {
                _failureCount = 0;
                if (_state == CircuitBreakerStateEnum.HalfOpen)
                {
                    _state = CircuitBreakerStateEnum.Closed;
                    Console.WriteLine("[CircuitBreaker] CLOSED after successful probe.");
                }
            }
        }

        /// <summary>
        /// Increments the failure counter; opens the circuit when the threshold is
        /// reached or the HalfOpen probe fails.
        /// </summary>
        public void RecordFailure()
        {
            lock (_lock)
            {
                _failureCount++;
                if (_state == CircuitBreakerStateEnum.HalfOpen ||
                    _failureCount >= _options.FailureThreshold)
                {
                    _state = CircuitBreakerStateEnum.Open;
                    _openedAt = DateTime.UtcNow;
                    Console.WriteLine($"[CircuitBreaker] OPENED after {_failureCount} failures.");
                }
            }
        }

        // ── persistence ───────────────────────────────────────────────────────

        /// <summary>Exports current state for persistence.</summary>
        public CircuitBreakerState ExportState() => new CircuitBreakerState()
        {
            FailureCount = _failureCount,
            State = _state.ToString(),
            OpenedAt = _openedAt.HasValue
                ? (DateTimeOffset?)new DateTimeOffset(_openedAt.Value, TimeSpan.Zero)
                : null
        };

        /// <summary>
        /// Restores from a persisted snapshot. If the circuit was Open and the
        /// open-duration has already elapsed since the snapshot was taken, it is
        /// restored as HalfOpen (allowing an immediate probe) rather than Open.
        /// </summary>
        public void ImportState(CircuitBreakerState s)
        {
            lock (_lock)
            {
                _failureCount = s.FailureCount;
                _openedAt = s.OpenedAt?.UtcDateTime;
                _state = Enum.TryParse<CircuitBreakerStateEnum>(s.State, out var parsed)
                    ? parsed
                    : CircuitBreakerStateEnum.Closed;

                if (_state == CircuitBreakerStateEnum.Open && _openedAt.HasValue &&
                    DateTime.UtcNow - _openedAt.Value > _options.OpenDuration)
                {
                    _state = CircuitBreakerStateEnum.HalfOpen;
                    Console.WriteLine("[CircuitBreaker] Restored as HALF-OPEN " +
                                      "(open duration elapsed while persisted).");
                }
            }
        }
    }
}
