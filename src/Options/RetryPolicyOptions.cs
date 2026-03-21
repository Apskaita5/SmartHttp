using System;
using System.Net;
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
        /// How long (in milliseconds) a TCP connection to a host may remain open
        /// before it is closed after the current request completes and replaced with
        /// a fresh connection on the next request. The replacement triggers a new DNS
        /// lookup, ensuring that IP changes from blue/green deployments or failovers
        /// are picked up within this interval.
        /// <para>
        /// Applied via <see cref="ServicePoint.ConnectionLeaseTimeout"/> in
        /// <see cref="AdaptiveRetryPolicy.EnsureDnsReset"/> on first use per host.
        /// Default: 60 000 ms (60 seconds).
        /// </para>
        /// </summary>
        public int ConnectionLeaseTimeoutMs { get; set; } = 60_000;

        /// <summary>
        /// Maximum number of concurrent TCP connections to a single host.
        /// <para>
        /// The .NET default inherited from the HTTP/1.1 spec is 2, which is
        /// far too low for production workloads. Applied via
        /// <see cref="ServicePoint.ConnectionLimit"/> in
        /// <see cref="AdaptiveRetryPolicy.EnsureDnsReset"/> on first use per host.
        /// Default: 100.
        /// </para>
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
