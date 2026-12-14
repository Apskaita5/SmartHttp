namespace A5Soft.Http
{
    /// <summary>
    /// The priority of a request waiting for throttle admission: requests with a higher priority
    /// are admitted first (see <see cref="IHttpRequestOptions.Priority"/>).
    /// </summary>
    public enum HttpRequestPriority
    {
        /// <summary>
        /// A request a user is waiting for.
        /// </summary>
        Interactive = 0,

        /// <summary>
        /// An ordinary request (default).
        /// </summary>
        Normal = 1,

        /// <summary>
        /// A batch or background request.
        /// </summary>
        Background = 2
    }
}
