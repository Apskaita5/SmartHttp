using A5Soft.Http.Internal;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Net;
using System.Net.Http;

namespace A5Soft.Http.Diagnostics.Context
{
    /// <summary>
    /// What is known about the response of a request (the headers part; the body is in
    /// <see cref="HttpAttemptContext.ErrorResponse"/> and <see cref="HttpAttemptDetails.ResponseBody"/>).
    /// </summary>
    public sealed class HttpResponseInfo
    {
        private const string SetCookieHeader = "Set-Cookie";


        internal HttpResponseInfo(HttpResponseMessage response, HttpStatusCode translatedStatus, bool includeHeaders)
        {
            StatusCode = (int)response.StatusCode;
            TranslatedStatusCode = (int)translatedStatus;
            ReasonPhrase = response.ReasonPhrase;
            HttpVersion = response.Version?.ToString();
            ContentType = response.Content?.Headers.ContentType?.MediaType;
            ContentLength = GetContentLength(response.Content);
            RateLimit = HttpRateLimitInfo.From(response);

            if (!includeHeaders) return;

            Headers = HttpDetailsCapture.ToHeaderDictionary(response.Headers, response.Content?.Headers);

            Headers.TryGetValue(SetCookieHeader, out var setCookieValues);
            HttpResponse.ParseSetCookieHeaders(setCookieValues, out var cookies, out var deletedCookies);
            Cookies = new ReadOnlyDictionary<string, string>(cookies);
            DeletedCookies = deletedCookies.AsReadOnly();
        }


        /// <summary>
        /// The status code as returned by the server.
        /// </summary>
        public int StatusCode { get; }

        /// <summary>
        /// The status code after translation by the request options (see
        /// <see cref="IHttpRequestOptions.TryTranslateHttpStatusCode(HttpStatusCode, out HttpStatusCode)"/>).
        /// </summary>
        public int TranslatedStatusCode { get; internal set; }

        /// <summary>
        /// The reason phrase sent by the server, if any.
        /// </summary>
        public string ReasonPhrase { get; }

        /// <summary>
        /// The HTTP version of the response, e.g. "1.1".
        /// </summary>
        public string HttpVersion { get; }

        /// <summary>
        /// The MIME type of the response body, without parameters, if any.
        /// </summary>
        public string ContentType { get; }

        /// <summary>
        /// The length of the response body in bytes, if known (not known e.g. for a decompressed body).
        /// </summary>
        public long? ContentLength { get; }

        /// <summary>
        /// Throttling instructions sent by the server (Retry-After, rate limit headers), or null if none.
        /// </summary>
        public HttpRateLimitInfo RateLimit { get; }

        /// <summary>
        /// All response headers including content headers and Set-Cookie (case insensitive names);
        /// null unless a logger is configured for the request.
        /// </summary>
        public IReadOnlyDictionary<string, IReadOnlyList<string>> Headers { get; }

        /// <summary>
        /// Cookies set by the response (excluding deleted ones); null unless a logger is configured.
        /// </summary>
        public IReadOnlyDictionary<string, string> Cookies { get; }

        /// <summary>
        /// Names of the cookies the response deleted; null unless a logger is configured.
        /// </summary>
        public IReadOnlyList<string> DeletedCookies { get; }


        private static long? GetContentLength(HttpContent content)
        {
            try
            {
                return content?.Headers.ContentLength;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
