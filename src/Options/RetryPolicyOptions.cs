using System;
using System.Net.Http;
using System.Threading;

namespace A5Soft.SmartHttp.Options
{
    /// <summary>
    /// Top-level configuration for <see cref="AdaptiveRetryPolicy"/>.
    /// </summary>
    public class RetryPolicyOptions
    {
        /// <summary>
        /// Maximum retry attempts after the initial request failure.
        /// Total attempts = MaxRetries + 1. Default: 5.
        /// </summary>
    public int MaxRetries { get; set; } = 5;

    /// <summary>
    /// Starting delay in milliseconds for exponential backoff, and the
    /// absolute floor applied by the delay clamp. Default: 500 ms.
    /// </summary>
    public double BaseDelayMs { get; set; } = 500;

    /// <summary>
    /// Maximum delay in milliseconds any computed delay may reach. Default: 30 000 ms.
    /// </summary>
    public double MaxDelayMs { get; set; } = 30_000;

    /// <summary>
    /// Exponential backoff multiplier applied per attempt.
    /// Formula: <c>BaseDelayMs × BackoffMultiplier^attempt</c>. Default: 2.0.
    /// </summary>
    public double BackoffMultiplier { get; set; } = 2.0;

    /// <summary>
    /// Number of recent events retained in each per-endpoint statistics window.
    /// Default: 200.
    /// </summary>
    public int StatisticsWindowSize { get; set; } = 200;

        /// <summary>
        /// Maximum lifetime of a pooled TCP connection.
        /// After this interval the connection is discarded and re-established,
        /// forcing a fresh DNS lookup. 5 minutes is the recommended default.
        /// See <see cref="SocketsHttpHandler.PooledConnectionLifetime"/>.
        /// </summary>
        public TimeSpan PooledConnectionLifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Maximum concurrent connections per server for the underlying
    /// <see cref="SocketsHttpHandler"/>. Default: 100.
    /// </summary>
    public int MaxConnectionsPerServer { get; set; } = 100;

    /// <summary>
    /// Overall <see cref="HttpClient.Timeout"/> applied to every request as a
    /// safety net. Per-request timeouts via <see cref="CancellationToken"/> are
    /// preferred for fine-grained control. Default: 100 seconds (HttpClient default).
    /// </summary>
    public TimeSpan HttpClientTimeout { get; set; } = TimeSpan.FromSeconds(100);

    /// <summary>Circuit-breaker options forwarded to each per-endpoint instance.</summary>
    public CircuitBreakerOptions CircuitBreakerOptions { get; set; } = new CircuitBreakerOptions();

    /// <summary>Learner options forwarded to each per-endpoint instance.</summary>
    public AdaptiveLearnerOptions LearnerOptions { get; set; } = new AdaptiveLearnerOptions();
}
}
