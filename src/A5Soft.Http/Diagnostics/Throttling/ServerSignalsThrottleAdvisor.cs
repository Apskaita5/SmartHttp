using A5Soft.Http.Diagnostics.Context;
using System;

namespace A5Soft.Http.Diagnostics.Throttling
{
    /// <summary>
    /// The default throttle advisor. It only follows what the server states explicitly; it guesses nothing:
    /// <list type="bullet">
    /// <item><description>429 (after translation) or 503 with Retry-After: pause the key for that time
    /// (a Retry-After of 0 means no pause);</description></item>
    /// <item><description>any response whose rate limit headers show an exhausted budget
    /// (Remaining = 0 with a reset time): pause the key until the reset;</description></item>
    /// <item><description>429 without such instructions: pause the key for the rule's
    /// <see cref="HttpThrottleRule.ThrottlingCooldown"/> (1 second by default).</description></item>
    /// </list>
    /// A 503 without instructions pauses nothing (it is retried as an ordinary transient failure).
    /// Derive from it to keep this behaviour and add your own.
    /// </summary>
    public class ServerSignalsThrottleAdvisor : IHttpThrottleAdvisor
    {
        /// <inheritdoc />
        public virtual HttpThrottleAdvice Advise(HttpAttemptContext attempt, HttpThrottleSnapshot keyState)
        {
            var response = attempt?.Response;
            if (null == response) return HttpThrottleAdvice.None;

            var rateLimit = response.RateLimit;
            var status = response.TranslatedStatusCode;

            // a. throttling with an explicit wait: 429, or 503 that carries a Retry-After
            if ((status == 429 || status == 503) && rateLimit?.RetryAfter is TimeSpan retryAfter)
                return retryAfter > TimeSpan.Zero ? new HttpThrottleAdvice(pauseFor: retryAfter) : HttpThrottleAdvice.None;

            // b. the server's budget is used up (any status): wait until it resets
            if (rateLimit?.Remaining == 0 && rateLimit.ResetUtc is DateTimeOffset reset)
            {
                var untilReset = reset - DateTimeOffset.UtcNow;
                if (untilReset > TimeSpan.Zero) return new HttpThrottleAdvice(pauseFor: untilReset);
            }

            // c. 429 without instructions: the configured cooldown of the key's rule
            var cooldown = keyState?.Rule?.ThrottlingCooldown ?? HttpThrottleRule.DefaultThrottlingCooldown;
            if (status == 429 && cooldown > TimeSpan.Zero) return new HttpThrottleAdvice(pauseFor: cooldown);

            return HttpThrottleAdvice.None;
        }
    }
}
