using A5Soft.Http.Diagnostics.Context;

namespace A5Soft.Http.Diagnostics
{
    /// <summary>
    /// Receives the data of every request sent and of every operation, e.g. to store it
    /// for analysis (see <see cref="IHttpRequestOptions.Logger"/>; null - no logging).
    /// </summary>
    /// <remarks>
    /// <para>The methods are called synchronously on the thread that ran the request, from many threads
    /// at once: an implementation must be thread safe and fast (e.g. put the context in a queue and
    /// write it on a background task). The contexts no longer change once passed to the logger.</para>
    /// <para>Values are passed as they are: redacting secrets (Authorization headers, cookies, tokens in
    /// query strings, passwords in forms) is the logger's responsibility.</para>
    /// <para>An exception thrown by a logger is written to <see cref="System.Diagnostics.Trace"/> and
    /// otherwise ignored; it never breaks a call.</para>
    /// </remarks>
    public interface IHttpLogger
    {
        /// <summary>
        /// What to capture; null - the <see cref="HttpLogPolicy"/> defaults. Read once per request.
        /// </summary>
        HttpLogPolicy Policy { get; }

        /// <summary>
        /// Called once for every request sent or rejected by the throttle (each leg of a file forwarding
        /// attempt), after the retry decision.
        /// </summary>
        /// <param name="attempt">the complete request context</param>
        void LogAttempt(HttpAttemptContext attempt);

        /// <summary>
        /// Called once per operation, when it ends: success, final failure, cancellation or a programming error.
        /// </summary>
        /// <param name="operation">the complete operation context with all its attempts</param>
        void LogOperation(HttpOperationContext operation);
    }
}
