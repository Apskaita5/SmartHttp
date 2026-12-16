using System;

namespace A5Soft.Http.Logging.Dal.Records
{
    /// <summary>
    /// One request sent (or rejected by the throttle): a row of the http_attempts table.
    /// </summary>
    /// <remarks>Times are UTC (stored without a time zone marker); durations are in milliseconds.
    /// Enumerations are stored as their names, so that the table reads well in ad hoc SQL.</remarks>
    public class HttpAttemptRecord
    {
        /// <summary>The row id (autoincrement), assigned on insert.</summary>
        public long? Id { get; set; }

        /// <summary>The operation (call) the attempt belongs to.</summary>
        public Guid OperationId { get; set; }

        /// <summary>0 - the first try, 1 - the first retry, etc.</summary>
        public int Attempt { get; set; }

        /// <summary>Single, Download or Upload.</summary>
        public string Leg { get; set; }

        public string Method { get; set; }

        /// <summary>Interactive, Normal or Background.</summary>
        public string Priority { get; set; }

        /// <summary>Scheme, host and port, e.g. https://api.example.com.</summary>
        public string Host { get; set; }

        /// <summary>The path template, IDs replaced with {id}.</summary>
        public string Endpoint { get; set; }

        /// <summary>The actual path (the query string is in the details, redacted).</summary>
        public string Path { get; set; }

        public DateTime StartedUtc { get; set; }

        public DateTime? SentUtc { get; set; }

        public double? TimeToHeadersMs { get; set; }

        public double? DurationMs { get; set; }

        public string ThrottleKey { get; set; }

        public string ThrottleRule { get; set; }

        public double ThrottleWaitMs { get; set; }

        /// <summary>Requests in flight for the key at admission.</summary>
        public int? ThrottleInFlight { get; set; }

        /// <summary>Requests waiting for the key at admission.</summary>
        public int? ThrottleQueueLength { get; set; }

        /// <summary>The effective rate of the key at admission (requests per second).</summary>
        public double? ThrottleRate { get; set; }

        public DateTime? ThrottlePausedUntilUtc { get; set; }

        /// <summary>Why the throttle rejected the request (rejections only).</summary>
        public string ThrottleRejectReason { get; set; }

        public double? ThrottleLowerBoundMs { get; set; }

        public double? ThrottleExpectedMs { get; set; }

        public int? Status { get; set; }

        public int? TranslatedStatus { get; set; }

        public string HttpVersion { get; set; }

        public string ContentType { get; set; }

        public long? ContentLength { get; set; }

        public double? RetryAfterMs { get; set; }

        public long? RateLimitLimit { get; set; }

        public long? RateLimitRemaining { get; set; }

        public DateTime? RateLimitResetUtc { get; set; }

        public string RateLimitPolicy { get; set; }

        /// <summary>The outcome kind: Success, StatusCode, Timeout, Network, Tls, Throttled, ...</summary>
        public string Outcome { get; set; }

        public bool IsTransient { get; set; }

        public bool BlamesServer { get; set; }

        /// <summary>The exception type(s), outermost first, e.g. HttpRequestException/SocketException.</summary>
        public string ErrorType { get; set; }

        /// <summary>A short description of the failure.</summary>
        public string ErrorDetail { get; set; }

        /// <summary>The wait before the retry that followed; null - no retry.</summary>
        public double? NextDelayMs { get; set; }

        /// <summary>Headers, cookies, bodies, the query string and the exception, redacted
        /// (failures and sampled successes only).</summary>
        public string DetailsJson { get; set; }
    }
}
