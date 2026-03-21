using System;

namespace A5Soft.SmartHttp
{
    // ═══════════════════════════════════════════════════════════════════════════
    //  EndpointKey  —  scheme + host + port + path, used for learning and stats
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Canonical key identifying a specific endpoint (<c>scheme://host[:port]/path</c>,
    /// query string excluded). Used as the key for per-endpoint
    /// <see cref="AdaptiveLearner"/>, <see cref="RetryStatistics"/>, and the
    /// path-scoped <see cref="CircuitBreaker"/> that guards against HTTP 500 errors.
    /// <para>
    /// <b>Why path-level granularity?</b>
    /// A 500 is a handler-level error: a broken route, a dependent microservice that
    /// only one endpoint relies on, or a partial deployment. Keeping these in
    /// per-path buckets prevents a broken <c>/v1/export</c> from tripping the circuit
    /// for a healthy <c>/v1/orders</c>. EMA delay learning is also per-path because
    /// endpoints can have very different cost profiles and rate-limit thresholds.
    /// </para>
    /// </summary>
    internal readonly struct EndpointKey : IEquatable<EndpointKey>
    {
        /// <summary>
        /// The canonical string form: <c>scheme://host[:port]/path</c>.
        /// Query string, fragment, and trailing slashes are stripped.
        /// Used as the dictionary key and for display in log messages.
        /// </summary>
        public readonly string Value;

        private EndpointKey(string value) => Value = value.Trim().ToLowerInvariant();

        /// <summary>
        /// Derives an <see cref="EndpointKey"/> from a full request URI.
        /// Strips the query string and fragment; normalises the port
        /// (omits it when it is the default for the scheme).
        /// </summary>
        /// <param name="uri">Absolute request URI.</param>
        public static EndpointKey From(Uri uri)
        {
            // Include port only when non-default to keep keys readable.
            var port = uri.IsDefaultPort ? string.Empty : $":{uri.Port}";
            // uri.AbsolutePath already excludes query and fragment.
            var key = $"{uri.Scheme}://{uri.Host}{port}{uri.AbsolutePath}";
            return new EndpointKey(key);
        }

        /// <inheritdoc/>
        public bool Equals(EndpointKey other) =>
            string.Equals(Value, other.Value, StringComparison.OrdinalIgnoreCase);

        /// <inheritdoc/>
        public override bool Equals(object obj) =>
            obj is EndpointKey other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() =>
            StringComparer.OrdinalIgnoreCase.GetHashCode(Value);

        /// <inheritdoc/>
        public override string ToString() => Value;
    }
}