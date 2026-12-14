using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace A5Soft.Http
{
    /// <summary>
    /// Executes http requests with retries, status code translation and uniform error handling.
    /// </summary>
    /// <remarks>
    /// <para>Failures are reported as <see cref="HttpException"/> (see <see cref="HttpException.FailureKind"/>).
    /// Cancellation by the caller is reported as <see cref="OperationCanceledException"/>.
    /// Programming errors (invalid arguments, invalid request, exceptions thrown by the callbacks)
    /// are not wrapped.</para>
    /// <para>The request factory is invoked for every attempt, because a request message
    /// (and its content) cannot be sent twice. The request messages are disposed by the service.</para>
    /// </remarks>
    public interface IHttpService
    {
        /// <summary>
        /// Makes an HTTP request, returns string response, cookies and headers set by the server.
        /// The response body is covered by <see cref="HttpClient.Timeout"/>.
        /// </summary>
        /// <param name="requestFactory">a method to create an HTTP request to make (invoked per attempt)</param>
        /// <param name="options">options for the request execution, null for the service defaults</param>
        /// <param name="ct">a cancellation token if any</param>
        /// <returns>string response, cookies and headers set by the server</returns>
        Task<HttpResponse> SendAsync(Func<HttpRequestMessage> requestFactory,
            IHttpRequestOptions options = null, CancellationToken ct = default);

        /// <summary>
        /// Makes an HTTP request and reads the response using a custom method (e.g. deserializes
        /// JSON straight from the response stream). The response is passed as soon as the headers
        /// are received, so <see cref="HttpClient.Timeout"/> does not cover reading the body;
        /// <see cref="IHttpRequestOptions.ReadIdleTimeout"/> fails a read that receives no data for too long,
        /// <see cref="IHttpRequestOptions.AttemptTimeout"/> limits the whole attempt.
        /// </summary>
        /// <typeparam name="T">a type of the result</typeparam>
        /// <param name="requestFactory">a method to create an HTTP request to make (invoked per attempt)</param>
        /// <param name="readResponse">a method to read the response; invoked only for an expected status code;
        /// must not dispose the response; network exceptions thrown while reading are retried;
        /// must use only the cancellation token it is given, because any
        /// <see cref="OperationCanceledException"/> it throws (other than the caller's cancellation)
        /// is reported as a timeout</param>
        /// <param name="options">options for the request execution, null for the service defaults</param>
        /// <param name="ct">a cancellation token if any</param>
        /// <returns>the result of <paramref name="readResponse"/></returns>
        Task<T> SendAsync<T>(Func<HttpRequestMessage> requestFactory,
            Func<HttpResponseMessage, CancellationToken, Task<T>> readResponse,
            IHttpRequestOptions options = null, CancellationToken ct = default);

        /// <summary>
        /// Makes an HTTP request and copies the response body to a target stream.
        /// Network failures while downloading are retried, failures to write to the target are not
        /// (they are reported as <see cref="HttpFailureKind.Target"/>). A read that receives no data for
        /// <see cref="IHttpRequestOptions.ReadIdleTimeout"/> fails as a timeout.
        /// </summary>
        /// <param name="requestFactory">a method to create an HTTP request to make (invoked per attempt)</param>
        /// <param name="openTarget">a method to open (create or truncate) the target stream; invoked
        /// once per attempt that gets an expected status code; the stream is disposed by the service</param>
        /// <param name="options">options for the request execution, null for the service defaults</param>
        /// <param name="ct">a cancellation token if any</param>
        Task DownloadAsync(Func<HttpRequestMessage> requestFactory,
            Func<CancellationToken, Task<Stream>> openTarget,
            IHttpRequestOptions options = null, CancellationToken ct = default);

        /// <summary>
        /// Downloads a file and uploads it to another endpoint in a single streaming pass,
        /// without buffering the file in memory or caching it on disk.
        /// </summary>
        /// <remarks>
        /// <para>The download response stream is used directly as the upload body, so bytes flow
        /// from the source to the target through a fixed-size buffer. If the download has no
        /// Content-Length (e.g. it was decompressed), the upload is sent with chunked transfer encoding
        /// if <see cref="ForwardFileSettings.AllowChunkedTransfer"/> is set (a target that requires
        /// a Content-Length will reject it); otherwise the operation fails.</para>
        /// <para>The MIME type is taken from the download's Content-Type header, or from
        /// <see cref="ForwardFileSettings.DefaultMimeType"/> if the header is missing, and is validated against
        /// <see cref="ForwardFileSettings.AllowedMimeTypes"/> before the upload request is created.
        /// A rejected type fails with <see cref="HttpFailureKind.ContentType"/> and is not retried.</para>
        /// <para>Because the source stream can only be read once, a failed attempt (download or upload)
        /// repeats the whole operation with new requests from both factories. The retry policy
        /// (number of retries, delays, transient status codes and exceptions, retrying non idempotent
        /// requests) is taken from the options of the request that failed. Whether a partially uploaded
        /// file is left on the target after a failed attempt depends on the target API.</para>
        /// <para>Timeouts: the download's <see cref="HttpClient.Timeout"/> and
        /// <see cref="IHttpRequestOptions.AttemptTimeout"/> cover only waiting for the download headers.
        /// The transfer itself happens while the upload request is sent, so it is covered by
        /// <see cref="HttpClient.Timeout"/> (100 s by default) and the upload options' AttemptTimeout.
        /// For large files use a client with an infinite Timeout and set the upload AttemptTimeout instead.</para>
        /// <para>A network failure while reading the download during the upload is reported
        /// and retried as a download failure (download URL and options); so is a download that sends no data
        /// for the download options' <see cref="IHttpRequestOptions.ReadIdleTimeout"/>.</para>
        /// <para>Logging: each leg is logged by the logger of its own options; the operation by the download
        /// options' logger (or the upload options' one if the download options have none).</para>
        /// </remarks>
        /// <param name="downloadRequestFactory">creates the request that downloads the file
        /// (invoked per attempt)</param>
        /// <param name="uploadRequestFactory">creates the request that uploads the file: method, URI, headers
        /// and, in the multipart mode, optionally a MultipartFormDataContent with other form fields
        /// (invoked per attempt)</param>
        /// <param name="settings">MIME type validation and upload mode settings</param>
        /// <param name="ct">a cancellation token, cancels the transfer in progress as well</param>
        /// <exception cref="ArgumentNullException">a factory or <paramref name="settings"/> is null</exception>
        /// <exception cref="ArgumentException"><paramref name="settings"/> are invalid: an invalid MIME type or pattern,
        /// or no multipart field name in the multipart mode</exception>
        /// <exception cref="InvalidOperationException">a factory returned null, the upload request has
        /// content that doesn't fit the upload mode, or the download has no Content-Length and
        /// <see cref="ForwardFileSettings.AllowChunkedTransfer"/> is not set</exception>
        /// <exception cref="HttpException">the download or upload failed (including
        /// <see cref="HttpFailureKind.ContentType"/> for a rejected MIME type)</exception>
        /// <exception cref="OperationCanceledException">the operation was cancelled through
        /// <paramref name="ct"/></exception>
        Task ForwardFileAsync(Func<HttpRequestMessage> downloadRequestFactory,
            Func<HttpRequestMessage> uploadRequestFactory, ForwardFileSettings settings,
            CancellationToken ct = default);
    }
}