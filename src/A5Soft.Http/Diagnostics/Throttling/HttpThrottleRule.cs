using A5Soft.Http.Diagnostics.Context;
using System;

namespace A5Soft.Http.Diagnostics.Throttling
{
    /// <summary>
    /// The limits a throttle key is enforced with. A rule applies to a host (<see cref="BaseUrl"/>),
    /// optionally narrowed to an endpoint (<see cref="PathTemplate"/>); the most specific matching rule wins.
    /// Requests of the same host (or host and endpoint) share one budget.
    /// </summary>
    public sealed class HttpThrottleRule
    {
        /// <summary>
        /// The default of <see cref="ThrottlingCooldown"/>.
        /// </summary>
        public static readonly TimeSpan DefaultThrottlingCooldown = TimeSpan.FromSeconds(1);


        /// <summary>
        /// Creates a new throttle rule.
        /// </summary>
        /// <param name="id">a unique id of the rule (written to the logs)</param>
        /// <param name="baseUrl">the host the rule applies to, e.g. "https://api.example.com";
        /// null - any host (each host still has its own budget)</param>
        /// <param name="pathTemplate">the endpoint the rule applies to, e.g. "/orders/{id}"
        /// (see <see cref="HttpUrlInfo.PathTemplate"/>, exact match, case insensitive);
        /// null - the whole host</param>
        /// <param name="maxConcurrency">the maximum number of requests in flight; null - no limit</param>
        /// <param name="ratePerSecond">the maximum average number of requests per second; null - no limit</param>
        /// <param name="burst">the number of requests that may be sent at once before the rate applies;
        /// null - the rate rounded up (at least 1)</param>
        /// <param name="minInterval">the minimum time between two requests; null - none</param>
        /// <param name="throttlingCooldown">how long to pause the key when the server answers 429 without
        /// throttling instructions; null - <see cref="DefaultThrottlingCooldown"/>,
        /// <see cref="TimeSpan.Zero"/> - no pause</param>
        public HttpThrottleRule(string id, string baseUrl = null, string pathTemplate = null,
            int? maxConcurrency = null, double? ratePerSecond = null, int? burst = null,
            TimeSpan? minInterval = null, TimeSpan? throttlingCooldown = null)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentNullException(nameof(id));
            if (maxConcurrency.HasValue && maxConcurrency.Value < 1)
                throw new ArgumentOutOfRangeException(nameof(maxConcurrency), "Must be at least 1.");
            if (ratePerSecond.HasValue && (double.IsNaN(ratePerSecond.Value) || ratePerSecond.Value <= 0))
                throw new ArgumentOutOfRangeException(nameof(ratePerSecond), "Must be greater than 0.");
            if (burst.HasValue && burst.Value < 1)
                throw new ArgumentOutOfRangeException(nameof(burst), "Must be at least 1.");
            if (minInterval.HasValue && minInterval.Value < TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(minInterval), "Must not be negative.");
            if (throttlingCooldown.HasValue && throttlingCooldown.Value < TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(throttlingCooldown), "Must not be negative.");

            Id = id.Trim();
            BaseUrl = null == baseUrl ? null : HttpUrlInfo.NormalizeBaseUrl(baseUrl, nameof(baseUrl));
            PathTemplate = HttpUrlInfo.NormalizePathTemplate(pathTemplate);
            MaxConcurrency = maxConcurrency;
            RatePerSecond = ratePerSecond;
            Burst = burst;
            MinInterval = minInterval ?? TimeSpan.Zero;
            ThrottlingCooldown = throttlingCooldown ?? DefaultThrottlingCooldown;
        }


        /// <summary>
        /// The rule for hosts without a configured rule: no limits, the default throttling cooldown.
        /// The server's throttling instructions (Retry-After, rate limit headers) still apply.
        /// </summary>
        public static HttpThrottleRule Default { get; } = new HttpThrottleRule("default");


        /// <summary>
        /// A unique id of the rule.
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// The host the rule applies to (normalized, see <see cref="HttpUrlInfo.BaseUrl"/>); null - any host.
        /// </summary>
        public string BaseUrl { get; }

        /// <summary>
        /// The endpoint the rule applies to (normalized: a leading '/', no trailing '/'); null - the whole host.
        /// </summary>
        public string PathTemplate { get; }

        /// <summary>
        /// The maximum number of requests in flight; null - no limit.
        /// </summary>
        public int? MaxConcurrency { get; }

        /// <summary>
        /// The maximum average number of requests per second; null - no limit.
        /// </summary>
        public double? RatePerSecond { get; }

        /// <summary>
        /// The number of requests that may be sent at once before the rate applies;
        /// null - the rate rounded up (at least 1).
        /// </summary>
        public int? Burst { get; }

        /// <summary>
        /// The minimum time between two requests; <see cref="TimeSpan.Zero"/> - none.
        /// </summary>
        public TimeSpan MinInterval { get; }

        /// <summary>
        /// How long to pause the key when the server answers 429 (after translation) without throttling
        /// instructions (no Retry-After, no exhausted rate limit budget). Default: 1 second;
        /// <see cref="TimeSpan.Zero"/> turns it off. Server instructions always take precedence.
        /// Simultaneous 429s don't add up: each one only extends the pause to its own arrival time
        /// plus the cooldown.
        /// </summary>
        public TimeSpan ThrottlingCooldown { get; }


        /// <summary>
        /// Whether the rule applies to the URL specified.
        /// </summary>
        public bool Matches(HttpUrlInfo url)
        {
            if (null == url) return false;
            if (null != BaseUrl && !string.Equals(BaseUrl, url.BaseUrl, StringComparison.OrdinalIgnoreCase))
                return false;
            return null == PathTemplate
                || string.Equals(PathTemplate, url.PathTemplate, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// How specific the rule is: an endpoint rule (2 or 3) beats a host rule (1), which beats a rule for any host (0).
        /// </summary>
        public int Specificity => (null != BaseUrl ? 1 : 0) + (null != PathTemplate ? 2 : 0);

        /// <inheritdoc />
        public override string ToString() => Id;
    }
}
