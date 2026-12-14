using A5Soft.Http.Diagnostics;
using A5Soft.Http.Diagnostics.Context;
using System;

namespace A5Soft.Http.Tests.Infrastructure
{
    /// <summary>
    /// Takes the retry decisions of <see cref="DefaultHttpRetryPolicy"/> (what is retried, how many times,
    /// Retry-After above the maximum delay), but waits only a few milliseconds, so retry tests run fast.
    /// </summary>
    public sealed class FastRetryPolicy : IHttpRetryPolicy
    {
        public static readonly FastRetryPolicy Instance = new FastRetryPolicy();

        public static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(10);


        public TimeSpan? GetRetryDelay(HttpAttemptContext failedAttempt)
        {
            return DefaultHttpRetryPolicy.Instance.GetRetryDelay(failedAttempt).HasValue ? Delay : (TimeSpan?)null;
        }
    }
}
