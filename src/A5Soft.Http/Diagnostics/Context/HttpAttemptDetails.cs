using System.Collections.Generic;

namespace A5Soft.Http.Diagnostics.Context
{
    /// <summary>
    /// The full details of a request and its response, captured for failed attempts and for
    /// a sample of successful ones (see <see cref="HttpLogPolicy"/>). Values are not redacted.
    /// </summary>
    public sealed class HttpAttemptDetails
    {
        internal HttpAttemptDetails(IReadOnlyDictionary<string, IReadOnlyList<string>> requestHeaders,
            IReadOnlyDictionary<string, string> requestCookies, HttpBodyInfo requestBody, HttpBodyInfo responseBody)
        {
            RequestHeaders = requestHeaders;
            RequestCookies = requestCookies;
            RequestBody = requestBody;
            ResponseBody = responseBody;
        }


        /// <summary>
        /// All request headers including content headers (case insensitive names).
        /// </summary>
        public IReadOnlyDictionary<string, IReadOnlyList<string>> RequestHeaders { get; }

        /// <summary>
        /// The cookies sent with the request (from the Cookie header).
        /// </summary>
        public IReadOnlyDictionary<string, string> RequestCookies { get; }

        /// <summary>
        /// The request body (files and streams as placeholders).
        /// </summary>
        public HttpBodyInfo RequestBody { get; }

        /// <summary>
        /// The response body: the text that was read, or a placeholder when the body was a stream.
        /// </summary>
        public HttpBodyInfo ResponseBody { get; }
    }
}
