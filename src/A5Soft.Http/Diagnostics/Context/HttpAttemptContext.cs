using A5Soft.Http.Diagnostics.Throttling;
using A5Soft.Http.Internal;
using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;

namespace A5Soft.Http.Diagnostics.Context
{
    /// <summary>
    /// Everything known about a single request sent by the http service: what was sent, how the throttle
    /// handled it, how long it took, what the server answered, the outcome and the retry decision.
    /// One per request attempt (a file forwarding attempt has two: the download and the upload).
    /// </summary>
    /// <remarks>
    /// <para>The service fills the context in while the request runs, on a single thread. Hooks receive it
    /// at defined points: the throttle and the retry policy before the retry decision
    /// (<see cref="NextDelay"/> not set yet), the logger after it, when the context no longer changes,
    /// so it can be read later on another thread.</para>
    /// </remarks>
    public sealed class HttpAttemptContext
    {
        private static readonly double TickFrequency = (double)TimeSpan.TicksPerSecond / Stopwatch.Frequency;

        private long? _sentTimestamp;


        internal HttpAttemptContext(HttpOperationContext operation, int attempt, HttpRequestLeg leg,
            HttpMethod method, Uri uri, IHttpRequestOptions options, DateTimeOffset notBefore)
        {
            Operation = operation;
            Attempt = attempt;
            Leg = leg;
            Method = method?.Method ?? string.Empty;
            Url = HttpUrlInfo.From(uri);
            IsIdempotent = null != method && method.IsIdempotent();
            Options = options;
            Priority = options.Priority;
            NotBefore = notBefore;
            StartedUtc = DateTimeOffset.UtcNow;
        }


        #region What is sent

        /// <summary>
        /// The operation (call) the request belongs to.
        /// </summary>
        public HttpOperationContext Operation { get; }

        /// <summary>
        /// The attempt number within the operation (0 - the first attempt).
        /// </summary>
        public int Attempt { get; }

        /// <summary>
        /// Which request of the attempt this is.
        /// </summary>
        public HttpRequestLeg Leg { get; }

        /// <summary>
        /// The HTTP method, e.g. "GET".
        /// </summary>
        public string Method { get; }

        /// <summary>
        /// The request URL, split into base URL, path, path template and query.
        /// </summary>
        public HttpUrlInfo Url { get; }

        /// <summary>
        /// Whether the HTTP method is idempotent (GET, HEAD, OPTIONS, TRACE, PUT, DELETE).
        /// </summary>
        public bool IsIdempotent { get; }

        /// <summary>
        /// The effective request options.
        /// </summary>
        public IHttpRequestOptions Options { get; }

        /// <summary>
        /// The priority of the request in the throttle queue.
        /// </summary>
        public HttpRequestPriority Priority { get; }

        /// <summary>
        /// The request was not to be sent before this time (the retry delay of the previous attempt).
        /// </summary>
        public DateTimeOffset NotBefore { get; }

        /// <summary>
        /// When the attempt started (before throttle admission).
        /// </summary>
        public DateTimeOffset StartedUtc { get; }

        #endregion

        #region Throttle

        /// <summary>
        /// The throttle key the request was counted against: the base URL, or the base URL and
        /// the path template of an endpoint rule.
        /// </summary>
        public string ThrottleKey { get; private set; }

        /// <summary>
        /// The id of the throttle rule applied.
        /// </summary>
        public string ThrottleRuleId { get; private set; }

        /// <summary>
        /// How long the request waited for throttle admission.
        /// </summary>
        public TimeSpan ThrottleWait { get; private set; }

        /// <summary>
        /// The state of the throttle key at admission or rejection.
        /// </summary>
        public HttpThrottleSnapshot ThrottleState { get; private set; }

        /// <summary>
        /// The wait estimates of a request the throttle rejected; null otherwise.
        /// </summary>
        public HttpThrottleEstimate ThrottleEstimate { get; private set; }

        #endregion

        #region Timing and response

        /// <summary>
        /// When the request was sent (after throttle admission); null if it was not sent.
        /// </summary>
        public DateTimeOffset? SentUtc { get; private set; }

        /// <summary>
        /// The time from sending to receiving the response headers.
        /// </summary>
        public TimeSpan? TimeToHeaders { get; private set; }

        /// <summary>
        /// The time from sending to the end of the attempt (body read or transferred); excludes the throttle wait.
        /// </summary>
        public TimeSpan? Duration { get; private set; }

        /// <summary>
        /// What is known about the response; null if no response was received.
        /// </summary>
        public HttpResponseInfo Response { get; private set; }

        /// <summary>
        /// The text of a failed response (at most 1 MB was read), or of a response whose MIME type was rejected.
        /// </summary>
        public string ErrorResponse { get; internal set; }

        #endregion

        #region Result

        /// <summary>
        /// The result of the request; null only while it runs, or if it broke off on a programming error.
        /// </summary>
        public HttpOutcome Outcome { get; private set; }

        /// <summary>
        /// The full request and response details; set for failures and sampled successes when a logger
        /// is configured (see <see cref="HttpLogPolicy"/>), null otherwise.
        /// </summary>
        public HttpAttemptDetails Details { get; internal set; }

        /// <summary>
        /// The retry decision: the delay before the next attempt, or null if there is none.
        /// Set on the attempt whose failure the decision was based on.
        /// </summary>
        public TimeSpan? NextDelay { get; private set; }

        #endregion

        #region Internal state

        /// <summary>
        /// The successful response text (string requests), for the log details.
        /// </summary>
        internal string ResponseBodyText { get; set; }

        internal bool IsLogged { get; set; }

        internal bool IsExpectedStatus => null != Response
            && Options.ExpectedOkStatusCodes.Contains((HttpStatusCode)Response.TranslatedStatusCode);

        internal bool IsTransientStatus => null != Response
            && Options.TransientStatusCodes.Contains((HttpStatusCode)Response.TranslatedStatusCode);

        internal void ThrottleAdmitted(string key, string ruleId, TimeSpan wait, HttpThrottleSnapshot state)
        {
            ThrottleKey = key;
            ThrottleRuleId = ruleId;
            ThrottleWait = wait;
            ThrottleState = state;
        }

        internal void ThrottleRejected(string key, string ruleId, HttpThrottleEstimate estimate,
            HttpThrottleSnapshot state)
        {
            ThrottleKey = key;
            ThrottleRuleId = ruleId;
            ThrottleWait = estimate?.Waited ?? TimeSpan.Zero;
            ThrottleState = state;
            ThrottleEstimate = estimate;
            Complete(HttpOutcome.Throttled(estimate?.Reason));
        }

        internal void Sent()
        {
            SentUtc = DateTimeOffset.UtcNow;
            _sentTimestamp = Stopwatch.GetTimestamp();
        }

        internal void HeadersReceived(HttpResponseMessage response, HttpStatusCode translatedStatus,
            bool includeHeaders)
        {
            TimeToHeaders = Elapsed();
            Response = new HttpResponseInfo(response, translatedStatus, includeHeaders);
        }

        internal void SetTranslatedStatus(HttpStatusCode status)
        {
            Response.TranslatedStatusCode = (int)status;
        }

        /// <summary>
        /// Sets the outcome; the first outcome set wins.
        /// </summary>
        internal void Complete(HttpOutcome outcome)
        {
            if (null != Outcome) return;

            Outcome = outcome;
            Duration = Elapsed();
        }

        internal void SetDecision(TimeSpan? nextDelay)
        {
            NextDelay = nextDelay;
        }

        private TimeSpan? Elapsed()
        {
            if (!_sentTimestamp.HasValue) return null;
            return TimeSpan.FromTicks((long)((Stopwatch.GetTimestamp() - _sentTimestamp.Value) * TickFrequency));
        }

        #endregion
    }
}
