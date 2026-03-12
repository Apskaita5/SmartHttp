using System;
using System.Net.Http;

namespace A5Soft.SmartHttp
{
    /// <summary>
    /// Thrown when all retry attempts raised transport-level
    /// <see cref="HttpRequestException"/> errors (no HTTP response was received).
    /// </summary>
    public class RetryExhaustedException : Exception
    {
        /// <summary>
        /// Thrown when all retry attempts raised transport-level
        /// <see cref="HttpRequestException"/> errors (no HTTP response was received).
        /// </summary>
        /// <param name="msg">Description including the retry count and endpoint key.</param>
        /// <param name="inner">The last <see cref="HttpRequestException"/> that was caught.</param>
        public RetryExhaustedException(string msg, Exception inner = null)
            : base(msg, inner) { }
    }
}
