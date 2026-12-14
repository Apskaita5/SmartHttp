namespace A5Soft.Http
{
    /// <summary>
    /// When the throttle rejects a request that waits for admission
    /// (see <see cref="IHttpRequestOptions.MaxThrottleWait"/>).
    /// </summary>
    public enum HttpThrottleRejectMode
    {
        /// <summary>
        /// Only when the request certainly cannot be admitted within the maximum throttle wait
        /// (a pause, the rate or the spacing alone exceed it). Never rejects a request that would have made it.
        /// </summary>
        WhenCertain = 0,

        /// <summary>
        /// Also when the expected wait (including the wait for a concurrency slot, estimated from
        /// the average duration of recent requests) exceeds the maximum throttle wait.
        /// Rejects earlier, but occasionally a request that would have made it.
        /// </summary>
        WhenLikely = 1
    }
}
