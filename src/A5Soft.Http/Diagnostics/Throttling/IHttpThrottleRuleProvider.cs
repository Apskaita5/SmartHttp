using A5Soft.Http.Diagnostics.Context;

namespace A5Soft.Http.Diagnostics.Throttling
{
    /// <summary>
    /// Supplies the throttle rule for a request (official limits, or limits learned from log analysis).
    /// </summary>
    /// <remarks>
    /// <para>Called for every request, outside any lock, from many threads: an implementation must be thread
    /// safe and fast. Rules must not change once handed out; to change the limits, return a new rule object
    /// (e.g. after reloading a rules file, swap the whole rule set). A changed rule is applied to its key with
    /// the key's next request; the key's current state (pause, requests in flight) is kept.</para>
    /// </remarks>
    public interface IHttpThrottleRuleProvider
    {
        /// <summary>
        /// Gets the most specific rule for the request, or null - <see cref="HttpThrottleRule.Default"/>.
        /// </summary>
        /// <param name="attempt">the request (only the request part is set)</param>
        HttpThrottleRule GetRule(HttpAttemptContext attempt);
    }
}
