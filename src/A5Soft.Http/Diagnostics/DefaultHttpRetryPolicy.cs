using A5Soft.Http.Diagnostics.Context;
using System;

namespace A5Soft.Http.Diagnostics
{
    /// <summary>
    /// The default retry policy: exponential backoff (1 s, 2 s, 4 s ... with ±20% jitter) honouring the server's
    /// Retry-After, limited by <see cref="IHttpRequestOptions.Retries"/> and <see cref="IHttpRequestOptions.MaxRetryDelay"/>.
    /// </summary>
    /// <remarks>
    /// <para>No retry when: the request succeeded; the failure is not transient; the throttle rejected
    /// the request (a retry would join the same queue); the retries are used up; a non idempotent request
    /// failed on the network level and <see cref="IHttpRequestOptions.RetryNonIdempotentRequests"/> is not set;
    /// or the server asked (Retry-After) for a longer wait than <see cref="IHttpRequestOptions.MaxRetryDelay"/>
    /// (the caller gets <see cref="HttpException.RetryNoSoonerThan"/> instead).</para>
    /// </remarks>
    public class DefaultHttpRetryPolicy : IHttpRetryPolicy
    {
        private static readonly TimeSpan MaxTimerSpan = TimeSpan.FromMilliseconds(int.MaxValue - 1);
        private static readonly object RandomLock = new object();
        private static readonly Random Random = new Random();


        /// <summary>
        /// The shared instance (the policy has no state).
        /// </summary>
        public static DefaultHttpRetryPolicy Instance { get; } = new DefaultHttpRetryPolicy();


        /// <inheritdoc />
        public virtual TimeSpan? GetRetryDelay(HttpAttemptContext failedAttempt)
        {
            var outcome = failedAttempt?.Outcome;
            if (null == outcome || outcome.IsSuccess || !outcome.IsTransient) return null;
            if (outcome.Kind == HttpOutcomeKind.Throttled || outcome.Kind == HttpOutcomeKind.Cancelled) return null;

            var options = failedAttempt.Options;
            if (failedAttempt.Attempt >= Math.Max(0, options.Retries)) return null;

            if (null != outcome.Exception && !failedAttempt.IsIdempotent && !options.RetryNonIdempotentRequests)
                return null;

            var maxDelay = options.MaxRetryDelay;
            if (maxDelay < TimeSpan.Zero) maxDelay = TimeSpan.Zero;
            if (maxDelay > MaxTimerSpan) maxDelay = MaxTimerSpan;

            var retryAfter = options.RespectRetryAfter ? failedAttempt.Response?.RateLimit?.RetryAfter : null;
            if (retryAfter.HasValue && retryAfter.Value > maxDelay) return null;

            var delay = GetBackoff(failedAttempt.Attempt + 1);
            if (retryAfter.HasValue && retryAfter.Value > delay) delay = retryAfter.Value;
            if (delay > maxDelay) delay = maxDelay;
            if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;

            return delay;
        }

        /// <summary>
        /// Gets the exponential backoff delay: 1 s, 2 s, 4 s, ... with ±20% jitter.
        /// </summary>
        /// <param name="attempt">next attempt count (1 for the first retry)</param>
        /// <returns>the delay before the attempt specified</returns>
        public static TimeSpan GetBackoff(int attempt)
        {
            var exponent = Math.Min(Math.Max(attempt, 1) - 1, 16);
            var baseMs = 1000d * Math.Pow(2, exponent);

            double jitter;
            lock (RandomLock) jitter = 0.8 + Random.NextDouble() * 0.4;

            return TimeSpan.FromMilliseconds(baseMs * jitter);
        }
    }
}
