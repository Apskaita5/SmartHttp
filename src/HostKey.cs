using System;

namespace A5Soft.SmartHttp
{
    // ═══════════════════════════════════════════════════════════════════════════
    //  HostKey  —  scheme + host + port, used for host-level circuit breaking
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Canonical key identifying a single origin server (<c>scheme://host[:port]</c>).
    /// Used as the key for the host-level <see cref="CircuitBreaker"/> that guards
    /// against 429 / 502 / 503 / 504 storms and transport-level failures.
    /// <para>
    /// <b>Why a separate host-level breaker?</b>
    /// Rate limits (HTTP 429) are almost always enforced by the server at the API-key,
    /// IP address, or account level — not at the individual URL path level. When you
    /// exhaust your quota hitting <c>/v1/search</c>, the server will equally reject
    /// requests to <c>/v1/orders</c>. Continuing to send those requests would just
    /// generate more 429s and potentially cause the server to impose a longer backoff
    /// penalty. The same logic applies to gateway errors (502/503/504) and transport
    /// failures: these reflect the health of the host, not a specific route.
    /// </para>
    /// </summary>
    internal readonly struct HostKey : IEquatable<HostKey>
    {
        /// <summary>The canonical string form: <c>scheme://host[:port]</c>.</summary>
        public readonly string Value;

        private HostKey(string value) => Value = value.Trim().ToLowerInvariant();

        /// <summary>
        /// Derives a <see cref="HostKey"/> from a request URI.
        /// Path, query string, and fragment are all discarded.
        /// </summary>
        public static HostKey From(Uri uri)
        {
            var port = uri.IsDefaultPort ? string.Empty : $":{uri.Port}";
            return new HostKey($"{uri.Scheme}://{uri.Host}{port}");
        }

        /// <inheritdoc/>
        public bool Equals(HostKey other) =>
            string.Equals(Value, other.Value, StringComparison.OrdinalIgnoreCase);

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is HostKey other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() =>
            StringComparer.OrdinalIgnoreCase.GetHashCode(Value);

        /// <inheritdoc/>
        public override string ToString() => Value;
    }
}
