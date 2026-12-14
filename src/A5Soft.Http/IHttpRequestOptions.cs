using A5Soft.Http.Diagnostics;
using System;
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace A5Soft.Http
{
    /// <summary>
    /// A base interface for http request options.
    /// </summary>
    /// <remarks>
    /// <para>Options are read by every request that uses them, from many threads: configure them once
    /// (e.g. at startup) and don't change them afterwards; for a variation, use a copy.</para>
    /// </remarks>
    public interface IHttpRequestOptions
    {
        /// <summary>
        /// Gets a number of retry attempts to make (default - 3).
        /// </summary>
        int Retries { get; }

        /// <summary>
        /// A collection of <see cref="HttpStatusCode"/> that are considered
        /// as a valid/expected http response to return.
        /// </summary>
        IReadOnlyCollection<HttpStatusCode> ExpectedOkStatusCodes { get; }

        /// <summary>
        /// A collection of <see cref="HttpStatusCode"/> (after translation) that indicate
        /// that the server might recover, i.e. the request should be retried.
        /// Keep 429 and 503 in it, so that throttled requests are retried.
        /// </summary>
        IReadOnlyCollection<HttpStatusCode> TransientStatusCodes { get; }

        /// <summary>
        /// Gets the retry policy; null - <see cref="DefaultHttpRetryPolicy"/>.
        /// </summary>
        IHttpRetryPolicy RetryPolicy { get; }

        /// <summary>
        /// Gets the maximum time to wait before a retry attempt. If the server asks for a longer wait
        /// (Retry-After), the request is not retried and <see cref="HttpException.RetryNoSoonerThan"/> is set.
        /// </summary>
        TimeSpan MaxRetryDelay { get; }

        /// <summary>
        /// Gets whether a Retry-After response header (if any) is used
        /// to extend the wait time before the next retry attempt.
        /// </summary>
        bool RespectRetryAfter { get; }

        /// <summary>
        /// Gets a timeout for a single attempt (including reading the response body), counted from throttle
        /// admission; null for no per attempt timeout (<see cref="System.Net.Http.HttpClient.Timeout"/> still applies
        /// until the response headers are received).
        /// </summary>
        TimeSpan? AttemptTimeout { get; }

        /// <summary>
        /// Gets the maximum time without any data while a response body is read as a stream
        /// (<see cref="IHttpService.SendAsync{T}"/>, downloads, file forwarding); a read that receives
        /// nothing for that long fails as a timeout. Null - no limit.
        /// </summary>
        TimeSpan? ReadIdleTimeout { get; }

        /// <summary>
        /// Gets the maximum time a request may wait for throttle admission, counted from when it is ready
        /// to be sent (after the retry delay); a request that cannot be admitted in time fails with
        /// <see cref="HttpFailureKind.Throttled"/>. Null - wait as long as needed.
        /// </summary>
        TimeSpan? MaxThrottleWait { get; }

        /// <summary>
        /// Gets when the throttle rejects a waiting request (see <see cref="HttpThrottleRejectMode"/>).
        /// </summary>
        HttpThrottleRejectMode ThrottleRejectMode { get; }

        /// <summary>
        /// Gets the priority of the request in the throttle queue.
        /// </summary>
        HttpRequestPriority Priority { get; }

        /// <summary>
        /// Gets whether non idempotent requests (POST, PATCH, etc.) are retried after a network failure
        /// or a timeout. Such a request might have been processed by the server already.
        /// Retries on transient status codes are not affected by this setting.
        /// </summary>
        bool RetryNonIdempotentRequests { get; }

        /// <summary>
        /// Gets the text encoding to read the response, null to use the charset of the response
        /// (or a byte order mark, or UTF-8 if neither is present). A charset that cannot be resolved
        /// fails a successful response with <see cref="InvalidOperationException"/> (register the code page
        /// provider, or set this encoding); an error response falls back to UTF-8.
        /// </summary>
        Encoding ResponseEncoding { get; }

        /// <summary>
        /// Gets the maximum number of response characters to include in an <see cref="HttpException"/> message.
        /// The full (error) response is still available in <see cref="HttpException.Response"/>.
        /// </summary>
        int MaxErrorResponseLength { get; }

        /// <summary>
        /// Gets the logger for the requests and operations; null - no logging (and no log data is collected).
        /// </summary>
        IHttpLogger Logger { get; }

        /// <summary>
        /// Gets whether the exception specified is transient, i.e. the request should be retried.
        /// </summary>
        /// <param name="exception">a network level exception thrown while executing the request</param>
        /// <returns>true if transient, false if not, null to use the default classification</returns>
        bool? IsTransientException(Exception exception);

        /// <summary>
        /// Attempts to translate the received HttpStatusCode <paramref name="current"/>
        /// to the actual HttpStatusCode <paramref name="translated"/>.
        /// </summary>
        /// <param name="current">the HttpStatusCode received from a server</param>
        /// <param name="translated">the actual HttpStatusCode that the server meant</param>
        /// <returns>true if the HttpStatusCode is actually translated</returns>
        /// <remarks>
        /// <para>Some servers return wrong codes, e.g. <see cref="HttpStatusCode.InternalServerError"/>
        /// instead of <see cref="HttpStatusCode.GatewayTimeout"/> or similar.</para>
        /// <para>Throttling: map every server-specific throttling signal (e.g. 403, 509, or a 200 whose
        /// body says "rate limit exceeded") to <see cref="HttpStatusCode"/> 429 (Too Many Requests).
        /// After translation the library treats as throttling: a 429, a 503 that carries throttling
        /// instructions (Retry-After, or rate-limit headers with an exhausted budget), and any response
        /// with an exhausted rate-limit budget. A 503 without such instructions is an ordinary transient
        /// failure (retried, but other calls are not paused); translate it to 429 if, for that server,
        /// it always means throttling. Keep 429 and 503 in <see cref="TransientStatusCodes"/>.</para>
        /// </remarks>
        bool TryTranslateHttpStatusCode(HttpStatusCode current, out HttpStatusCode translated);

        /// <summary>
        /// Attempts to translate the received HttpStatusCode <paramref name="current"/>
        /// to the actual HttpStatusCode <paramref name="translated"/>.
        /// Only applied by methods that read the response as a string.
        /// </summary>
        /// <param name="current">the HttpStatusCode received from a server</param>
        /// <param name="response">the response (string) received from a server</param>
        /// <param name="translated">the actual HttpStatusCode that the server meant</param>
        /// <returns>true if the HttpStatusCode is actually translated</returns>
        /// <remarks><para>Some servers return wrong codes, e.g. <see cref="HttpStatusCode.InternalServerError"/>
        /// instead of <see cref="HttpStatusCode.GatewayTimeout"/> or similar.</para>
        /// <para>Some servers return wrong codes, e.g. <see cref="HttpStatusCode.OK"/>
        /// yet the response string indicates that it is actually an error: <see cref="HttpStatusCode.InternalServerError"/>,
        /// <see cref="HttpStatusCode.GatewayTimeout"/> or similar; e.g. a 200 OK whose body says
        /// "rate limit exceeded" should be translated to 429 (Too Many Requests), so that it is handled
        /// as throttling (see <see cref="TryTranslateHttpStatusCode(HttpStatusCode, out HttpStatusCode)"/>).</para></remarks>
        bool TryTranslateHttpStatusCode(HttpStatusCode current, string response, out HttpStatusCode translated);
    }
}
