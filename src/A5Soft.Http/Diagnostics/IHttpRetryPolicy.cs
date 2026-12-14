using A5Soft.Http.Diagnostics.Context;
using System;

namespace A5Soft.Http.Diagnostics
{
    /// <summary>
    /// Decides whether and when a failed request is retried within the same call
    /// (see <see cref="IHttpRequestOptions.RetryPolicy"/>).
    /// </summary>
    public interface IHttpRetryPolicy
    {
        /// <summary>
        /// Gets the minimum delay before the next attempt (the throttle may hold the request longer),
        /// or null if the request should not be retried.
        /// </summary>
        /// <param name="failedAttempt">the failed request; <see cref="HttpAttemptContext.Operation"/>
        /// gives the previous attempts</param>
        /// <returns>the minimum delay before the next attempt, or null - no retry</returns>
        TimeSpan? GetRetryDelay(HttpAttemptContext failedAttempt);
    }
}
