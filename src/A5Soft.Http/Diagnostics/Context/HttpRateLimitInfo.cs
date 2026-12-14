using System;
using System.Globalization;
using System.Linq;
using System.Net.Http;

namespace A5Soft.Http.Diagnostics.Context
{
    /// <summary>
    /// Throttling instructions a server sent with a response: Retry-After and the rate limit headers
    /// (RateLimit-Limit/-Remaining/-Reset, the structured RateLimit header and the X-RateLimit-* variants).
    /// </summary>
    public sealed class HttpRateLimitInfo
    {
        private static readonly char[] ValueSeparators = { ',', ';' };
        private static readonly string[] LimitHeaders = { "RateLimit-Limit", "X-RateLimit-Limit", "X-Rate-Limit-Limit" };
        private static readonly string[] RemainingHeaders =
            { "RateLimit-Remaining", "X-RateLimit-Remaining", "X-Rate-Limit-Remaining" };
        private static readonly string[] ResetHeaders = { "RateLimit-Reset", "X-RateLimit-Reset", "X-Rate-Limit-Reset" };


        private HttpRateLimitInfo(long? limit, long? remaining, DateTimeOffset? resetUtc, TimeSpan? retryAfter,
            string policy)
        {
            Limit = limit;
            Remaining = remaining;
            ResetUtc = resetUtc;
            RetryAfter = retryAfter;
            Policy = policy;
        }


        /// <summary>
        /// The request budget of the current window, if the server sent it.
        /// </summary>
        public long? Limit { get; }

        /// <summary>
        /// The requests left in the current window, if the server sent it.
        /// </summary>
        public long? Remaining { get; }

        /// <summary>
        /// When the current window resets, if the server sent it.
        /// </summary>
        public DateTimeOffset? ResetUtc { get; }

        /// <summary>
        /// How long the server asked to wait (Retry-After), counted from when the response arrived.
        /// </summary>
        public TimeSpan? RetryAfter { get; }

        /// <summary>
        /// The raw RateLimit-Policy header, if any (kept for analysis).
        /// </summary>
        public string Policy { get; }


        /// <summary>
        /// Gets the throttling instructions of a response, or null if it has none.
        /// </summary>
        internal static HttpRateLimitInfo From(HttpResponseMessage response)
        {
            if (null == response) return null;

            var now = DateTimeOffset.UtcNow;

            TimeSpan? retryAfter = null;
            var retryAfterHeader = response.Headers.RetryAfter;
            if (retryAfterHeader?.Delta != null) retryAfter = retryAfterHeader.Delta.Value;
            else if (retryAfterHeader?.Date != null) retryAfter = retryAfterHeader.Date.Value - now;
            if (retryAfter.HasValue && retryAfter.Value < TimeSpan.Zero) retryAfter = TimeSpan.Zero;

            var limit = GetFirstNumber(response, LimitHeaders);
            var remaining = GetFirstNumber(response, RemainingHeaders);
            var reset = GetFirstNumber(response, ResetHeaders);

            ParseStructuredHeader(GetFirstValue(response, "RateLimit"), ref limit, ref remaining, ref reset);

            var policy = GetFirstValue(response, "RateLimit-Policy");

            if (!retryAfter.HasValue && !limit.HasValue && !remaining.HasValue && !reset.HasValue
                && string.IsNullOrWhiteSpace(policy)) return null;

            return new HttpRateLimitInfo(
                limit.HasValue ? (long?)limit.Value : null,
                remaining.HasValue ? (long?)Math.Max(0, (long)remaining.Value) : null,
                reset.HasValue ? ToResetTime(reset.Value, now) : (DateTimeOffset?)null,
                retryAfter,
                policy);
        }


        /// <summary>
        /// A reset value is either a number of seconds (the standard) or, as some servers send it,
        /// a Unix time in seconds or milliseconds.
        /// </summary>
        private static DateTimeOffset ToResetTime(double value, DateTimeOffset now)
        {
            if (value >= 1e12) return DateTimeOffset.FromUnixTimeMilliseconds((long)value);
            if (value >= 1e9) return DateTimeOffset.FromUnixTimeSeconds((long)value);
            return now + TimeSpan.FromSeconds(Math.Max(0, value));
        }

        /// <summary>
        /// Parses the structured RateLimit header: "limit=100, remaining=50, reset=30" (older drafts)
        /// or "\"default\";r=50;t=30" (newer drafts).
        /// </summary>
        private static void ParseStructuredHeader(string value, ref double? limit, ref double? remaining,
            ref double? reset)
        {
            if (string.IsNullOrWhiteSpace(value)) return;

            foreach (var token in value.Split(',', ';'))
            {
                var assignmentPos = token.IndexOf('=');
                if (assignmentPos <= 0) continue;

                var name = token.Substring(0, assignmentPos).Trim().ToLowerInvariant();
                if (!TryParseNumber(token.Substring(assignmentPos + 1), out var number)) continue;

                if ((name == "limit" || name == "l") && !limit.HasValue) limit = number;
                else if ((name == "remaining" || name == "r") && !remaining.HasValue) remaining = number;
                else if ((name == "reset" || name == "t") && !reset.HasValue) reset = number;
            }
        }

        private static double? GetFirstNumber(HttpResponseMessage response, string[] headerNames)
        {
            foreach (var headerName in headerNames)
            {
                var value = GetFirstValue(response, headerName);
                if (null == value) continue;

                // some servers send several windows ("100, 1000") or parameters ("100;w=60"): take the first
                var end = value.IndexOfAny(ValueSeparators);
                if (TryParseNumber(end < 0 ? value : value.Substring(0, end), out var number)) return number;
            }

            return null;
        }

        private static string GetFirstValue(HttpResponseMessage response, string headerName)
        {
            try
            {
                return response.Headers.TryGetValues(headerName, out var values)
                    ? values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim()
                    : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool TryParseNumber(string value, out double number)
        {
            return double.TryParse(value?.Trim().Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture,
                out number) && !double.IsNaN(number) && !double.IsInfinity(number);
        }
    }
}
