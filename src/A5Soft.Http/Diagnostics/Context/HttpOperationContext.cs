using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;

namespace A5Soft.Http.Diagnostics.Context
{
    /// <summary>
    /// A single call to the http service (an operation) and all its attempts.
    /// </summary>
    public sealed class HttpOperationContext
    {
        private static readonly double TickFrequency = (double)TimeSpan.TicksPerSecond / Stopwatch.Frequency;

        private readonly long _startTimestamp;
        private volatile HttpAttemptContext[] _attempts = Array.Empty<HttpAttemptContext>();


        internal HttpOperationContext(HttpOperationKind kind)
        {
            OperationId = Guid.NewGuid();
            Kind = kind;
            StartedUtc = DateTimeOffset.UtcNow;
            _startTimestamp = Stopwatch.GetTimestamp();
        }


        /// <summary>
        /// A unique id of the operation, shared by all its attempts.
        /// </summary>
        public Guid OperationId { get; }

        /// <summary>
        /// The kind of the operation.
        /// </summary>
        public HttpOperationKind Kind { get; }

        /// <summary>
        /// When the operation started.
        /// </summary>
        public DateTimeOffset StartedUtc { get; }

        /// <summary>
        /// All requests sent (or rejected by the throttle) so far, in order.
        /// </summary>
        public IReadOnlyList<HttpAttemptContext> Attempts => _attempts;

        /// <summary>
        /// Whether the operation succeeded; null while it runs.
        /// </summary>
        public bool? Succeeded { get; private set; }

        /// <summary>
        /// The total duration of the operation; null while it runs.
        /// </summary>
        public TimeSpan? Duration { get; private set; }

        /// <summary>
        /// The total time spent waiting between attempts (retry delays).
        /// </summary>
        public TimeSpan TotalRetryDelay => TimeSpan.FromTicks(_attempts.Sum(a => a.NextDelay?.Ticks ?? 0));

        /// <summary>
        /// The total time requests waited for throttle admission.
        /// </summary>
        public TimeSpan TotalThrottleWait => TimeSpan.FromTicks(_attempts.Sum(a => a.ThrottleWait.Ticks));

        /// <summary>
        /// The last request of the operation, if any.
        /// </summary>
        public HttpAttemptContext LastAttempt
        {
            get
            {
                var attempts = _attempts;
                return attempts.Length > 0 ? attempts[attempts.Length - 1] : null;
            }
        }


        internal bool IsFinished => Succeeded.HasValue;

        internal HttpAttemptContext StartAttempt(int attempt, HttpRequestLeg leg, HttpMethod method, Uri uri,
            IHttpRequestOptions options, DateTimeOffset notBefore)
        {
            var result = new HttpAttemptContext(this, attempt, leg, method, uri, options, notBefore);

            // a new array, so that a logger reading the list on another thread never sees it change
            var attempts = new HttpAttemptContext[_attempts.Length + 1];
            Array.Copy(_attempts, attempts, _attempts.Length);
            attempts[attempts.Length - 1] = result;
            _attempts = attempts;

            return result;
        }

        internal void Finish(bool succeeded)
        {
            if (IsFinished) return;

            Duration = TimeSpan.FromTicks((long)((Stopwatch.GetTimestamp() - _startTimestamp) * TickFrequency));
            Succeeded = succeeded;
        }
    }
}
