using A5Soft.Http.Diagnostics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;

namespace A5Soft.Http
{
    /// <summary>
    /// Http request execution options.
    /// Default values: all 2xx status codes are a success (a redirect response is a failure unless added to
    /// <see cref="ExpectedOkStatusCodes"/>); 3 retries with exponential backoff (1 s, 2 s, 4 s... with ±20% jitter,
    /// at most 30 s) on 408, 429, 500, 502, 503 and 504, honouring Retry-After; non idempotent requests (POST, PATCH)
    /// are retried after a timeout or a network failure as well; a read without data for 60 s fails;
    /// a request waits for throttle admission at most 90 s; no logging.
    /// </summary>
    /// <remarks>
    /// <para>Options are read by every request that uses them, from many threads: configure them once
    /// (e.g. at startup) and don't change them afterwards; for a variation, change a <see cref="Clone"/>.</para>
    /// <para><see cref="RetryNonIdempotentRequests"/> is set by default: a POST or PATCH that times out is sent
    /// again; set it to false for APIs where a repeated request creates duplicates.</para>
    /// <para>Map server-specific throttling codes to 429 with <see cref="StatusCodeTranslations"/> or
    /// <see cref="StatusCodeTranslator"/> (see <see cref="IHttpRequestOptions.TryTranslateHttpStatusCode(HttpStatusCode, out HttpStatusCode)"/>).</para>
    /// </remarks>
    public class HttpRequestOptions : IHttpRequestOptions
    {
        /// <summary>
        /// The maximum value of <see cref="Retries"/>.
        /// </summary>
        public const int MaxRetries = 10;

        // hash sets: the status code checks run several times per response (O(1) instead of a linear search)
        private static readonly IReadOnlyCollection<HttpStatusCode> DefaultOkStatusCodes
            = new HashSet<HttpStatusCode>(Enumerable.Range(200, 100).Select(c => (HttpStatusCode)c));
        private static readonly IReadOnlyCollection<HttpStatusCode> DefaultTransientStatusCodes
            = new HashSet<HttpStatusCode>
            {
                HttpStatusCode.RequestTimeout,      // 408
                (HttpStatusCode)429,                // Too Many Requests
                HttpStatusCode.InternalServerError, // 500
                HttpStatusCode.BadGateway,          // 502
                HttpStatusCode.ServiceUnavailable,  // 503
                HttpStatusCode.GatewayTimeout       // 504
            };
        private static readonly TimeSpan DefaultMaxRetryDelay = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan DefaultReadIdleTimeout = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan DefaultMaxThrottleWait = TimeSpan.FromSeconds(90);
        private static readonly TimeSpan MaxTimerSpan = TimeSpan.FromMilliseconds(int.MaxValue - 1);

        private int _retries = 3;
        private IReadOnlyCollection<HttpStatusCode> _expectedOkStatusCodes = DefaultOkStatusCodes;
        private IReadOnlyCollection<HttpStatusCode> _transientStatusCodes = DefaultTransientStatusCodes;
        private IHttpRetryPolicy _retryPolicy = DefaultHttpRetryPolicy.Instance;
        private TimeSpan _maxRetryDelay = DefaultMaxRetryDelay;
        private TimeSpan? _attemptTimeout;
        private TimeSpan? _readIdleTimeout = DefaultReadIdleTimeout;
        private TimeSpan? _maxThrottleWait = DefaultMaxThrottleWait;
        private int _maxErrorResponseLength = 2048;


        /// <summary>
        /// Gets or sets a number of retry attempts to make (default - 3, range 0 to <see cref="MaxRetries"/>).
        /// </summary>
        public int Retries
        {
            get => _retries;
            set => _retries = WithinRange(value, 0, MaxRetries);
        }

        /// <summary>
        /// Gets or sets the retry policy (null - <see cref="DefaultHttpRetryPolicy"/>).
        /// </summary>
        public IHttpRetryPolicy RetryPolicy
        {
            get => _retryPolicy;
            set => _retryPolicy = value ?? DefaultHttpRetryPolicy.Instance;
        }

        /// <summary>
        /// Gets or sets the maximum time to wait before a retry attempt (default - 30 s). If the server asks
        /// for a longer wait (Retry-After), the request is not retried and
        /// <see cref="HttpException.RetryNoSoonerThan"/> is set.
        /// </summary>
        public TimeSpan MaxRetryDelay
        {
            get => _maxRetryDelay;
            set => _maxRetryDelay = value < TimeSpan.Zero ? TimeSpan.Zero
                : (value > MaxTimerSpan ? MaxTimerSpan : value);
        }

        /// <inheritdoc />
        public bool RespectRetryAfter { get; set; } = true;

        /// <summary>
        /// Gets or sets a timeout for a single attempt (including reading the response body), counted from
        /// throttle admission; null or a non positive value for no per attempt timeout (default - null).
        /// For downloads it covers the whole download, so set it with the file size in mind.
        /// </summary>
        public TimeSpan? AttemptTimeout
        {
            get => _attemptTimeout;
            set => _attemptTimeout = ToTimerSpan(value);
        }

        /// <summary>
        /// Gets or sets the maximum time without any data while a response body is read as a stream
        /// (default - 60 s); null or a non positive value - no limit.
        /// </summary>
        public TimeSpan? ReadIdleTimeout
        {
            get => _readIdleTimeout;
            set => _readIdleTimeout = ToTimerSpan(value);
        }

        /// <summary>
        /// Gets or sets the maximum time a request may wait for throttle admission (default - 90 s);
        /// null - wait as long as needed; zero - only if it can be admitted at once.
        /// </summary>
        public TimeSpan? MaxThrottleWait
        {
            get => _maxThrottleWait;
            set => _maxThrottleWait = value.HasValue && value.Value < TimeSpan.Zero ? TimeSpan.Zero : value;
        }

        /// <inheritdoc />
        public HttpThrottleRejectMode ThrottleRejectMode { get; set; } = HttpThrottleRejectMode.WhenCertain;

        /// <inheritdoc />
        public HttpRequestPriority Priority { get; set; } = HttpRequestPriority.Normal;

        /// <summary>
        /// Gets or sets a collection of <see cref="HttpStatusCode"/> that are considered
        /// as a valid/expected http response to return (null or empty - all 2xx codes).
        /// </summary>
        public IReadOnlyCollection<HttpStatusCode> ExpectedOkStatusCodes
        {
            get => _expectedOkStatusCodes;
            set => _expectedOkStatusCodes = (null == value || value.Count < 1)
                ? DefaultOkStatusCodes
                : new HashSet<HttpStatusCode>(value);
        }

        /// <summary>
        /// Gets or sets a collection of <see cref="HttpStatusCode"/> that should be retried
        /// (null - the default 408, 429, 500, 502, 503 and 504; empty - never retry on a status code).
        /// </summary>
        public IReadOnlyCollection<HttpStatusCode> TransientStatusCodes
        {
            get => _transientStatusCodes;
            set => _transientStatusCodes = null == value ? DefaultTransientStatusCodes : new HashSet<HttpStatusCode>(value);
        }

        /// <inheritdoc />
        public bool RetryNonIdempotentRequests { get; set; } = true;

        /// <inheritdoc />
        public Encoding ResponseEncoding { get; set; }

        /// <summary>
        /// Gets or sets the maximum number of response characters to include
        /// in an <see cref="HttpException"/> message (default - 2048).
        /// </summary>
        public int MaxErrorResponseLength
        {
            get => _maxErrorResponseLength;
            set => _maxErrorResponseLength = value < 0 ? 0 : value;
        }

        /// <inheritdoc />
        public IHttpLogger Logger { get; set; }

        /// <summary>
        /// Gets or sets a static status code translation map (received code - actual code).
        /// Map server-specific throttling codes to 429; see
        /// <see cref="IHttpRequestOptions.TryTranslateHttpStatusCode(HttpStatusCode, out HttpStatusCode)"/>.
        /// </summary>
        public IReadOnlyDictionary<HttpStatusCode, HttpStatusCode> StatusCodeTranslations { get; set; }

        /// <summary>
        /// Gets or sets a status code translator that uses the response string;
        /// returns null if no translation is needed. Map server-specific throttling signals to 429; see
        /// <see cref="IHttpRequestOptions.TryTranslateHttpStatusCode(HttpStatusCode, out HttpStatusCode)"/>.
        /// </summary>
        public Func<HttpStatusCode, string, HttpStatusCode?> StatusCodeTranslator { get; set; }

        /// <summary>
        /// Gets or sets a custom transient exception classifier;
        /// returns null to use the default classification.
        /// </summary>
        public Func<Exception, bool?> TransientExceptionClassifier { get; set; }


        /// <inheritdoc />
        public bool? IsTransientException(Exception exception)
        {
            return TransientExceptionClassifier?.Invoke(exception);
        }

        /// <inheritdoc />
        public bool TryTranslateHttpStatusCode(HttpStatusCode current, out HttpStatusCode translated)
        {
            if (null != StatusCodeTranslations && StatusCodeTranslations.TryGetValue(current, out var result))
            {
                translated = result;
                return true;
            }

            translated = current;
            return false;
        }

        /// <inheritdoc />
        public bool TryTranslateHttpStatusCode(HttpStatusCode current, string response, out HttpStatusCode translated)
        {
            var result = StatusCodeTranslator?.Invoke(current, response);
            if (result.HasValue)
            {
                translated = result.Value;
                return true;
            }

            translated = current;
            return false;
        }

        /// <summary>
        /// Creates a (shallow) copy of the options.
        /// </summary>
        /// <returns>a (shallow) copy of the options</returns>
        public HttpRequestOptions Clone()
        {
            return new HttpRequestOptions
            {
                _retries = _retries,
                _retryPolicy = _retryPolicy,
                _maxRetryDelay = _maxRetryDelay,
                RespectRetryAfter = RespectRetryAfter,
                _attemptTimeout = _attemptTimeout,
                _readIdleTimeout = _readIdleTimeout,
                _maxThrottleWait = _maxThrottleWait,
                ThrottleRejectMode = ThrottleRejectMode,
                Priority = Priority,
                _expectedOkStatusCodes = _expectedOkStatusCodes,
                _transientStatusCodes = _transientStatusCodes,
                RetryNonIdempotentRequests = RetryNonIdempotentRequests,
                ResponseEncoding = ResponseEncoding,
                _maxErrorResponseLength = _maxErrorResponseLength,
                Logger = Logger,
                StatusCodeTranslations = StatusCodeTranslations,
                StatusCodeTranslator = StatusCodeTranslator,
                TransientExceptionClassifier = TransientExceptionClassifier
            };
        }


        private static int WithinRange(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static TimeSpan? ToTimerSpan(TimeSpan? value)
        {
            if (!value.HasValue || value.Value <= TimeSpan.Zero) return null;
            return value.Value > MaxTimerSpan ? MaxTimerSpan : value.Value;
        }
    }
}
