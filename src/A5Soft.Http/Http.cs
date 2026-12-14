using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace A5Soft.Http
{
    /// <summary>
    /// Static facade over <see cref="HttpService.Default"/> and request building helpers.
    /// </summary>
    public static class Http
    {
        private const int FileBufferSize = 81920;


        /// <summary>
        /// Makes an HTTP request using <see cref="HttpService.Default"/>,
        /// returns string response, cookies and headers set by the server.
        /// </summary>
        /// <param name="requestFactory">a method to create an HTTP request to make (invoked per attempt)</param>
        /// <param name="options">options for the request execution, null for the service defaults</param>
        /// <param name="ct">a cancellation token if any</param>
        /// <returns>string response, cookies and headers set by the server</returns>
        public static Task<HttpResponse> SendAsync(this Func<HttpRequestMessage> requestFactory,
            IHttpRequestOptions options = null, CancellationToken ct = default)
        {
            return HttpService.Default.SendAsync(requestFactory, options, ct);
        }

        /// <summary>
        /// Makes an HTTP request using <see cref="HttpService.Default"/>
        /// and reads the response using a custom method (see <see cref="IHttpService.SendAsync{T}"/>).
        /// </summary>
        public static Task<T> SendAsync<T>(this Func<HttpRequestMessage> requestFactory,
            Func<HttpResponseMessage, CancellationToken, Task<T>> readResponse,
            IHttpRequestOptions options = null, CancellationToken ct = default)
        {
            return HttpService.Default.SendAsync(requestFactory, readResponse, options, ct);
        }

        /// <summary>
        /// Makes an HTTP request using <see cref="HttpService.Default"/> and copies the response body
        /// to a target stream (see <see cref="IHttpService.DownloadAsync"/>).
        /// </summary>
        public static Task DownloadAsync(this Func<HttpRequestMessage> requestFactory,
            Func<CancellationToken, Task<Stream>> openTarget,
            IHttpRequestOptions options = null, CancellationToken ct = default)
        {
            return HttpService.Default.DownloadAsync(requestFactory, openTarget, options, ct);
        }

        /// <summary>
        /// Makes an HTTP request using <see cref="HttpService.Default"/> and saves the response body
        /// to a file (see <see cref="DownloadToFileAsync(IHttpService, Func{HttpRequestMessage}, string, IHttpRequestOptions, CancellationToken)"/>).
        /// </summary>
        public static Task DownloadToFileAsync(this Func<HttpRequestMessage> requestFactory,
            string filePath, IHttpRequestOptions options = null, CancellationToken ct = default)
        {
            return HttpService.Default.DownloadToFileAsync(requestFactory, filePath, options, ct);
        }

        /// <summary>
        /// Makes an HTTP request and saves the response body to a file.
        /// The body is written to "filePath.partial" first and moved to <paramref name="filePath"/>
        /// (replacing an existing file) only when the download succeeds, so a failed download
        /// never leaves a truncated file behind.
        /// Do not download to the same <paramref name="filePath"/> from several calls at once:
        /// they share the same ".partial" file, so all but the first one fail
        /// with <see cref="HttpFailureKind.Target"/>.
        /// </summary>
        /// <param name="service">an http service to use</param>
        /// <param name="requestFactory">a method to create an HTTP request to make (invoked per attempt)</param>
        /// <param name="filePath">a path of the file to save the response to</param>
        /// <param name="options">options for the request execution, null for the service defaults</param>
        /// <param name="ct">a cancellation token if any</param>
        public static async Task DownloadToFileAsync(this IHttpService service,
            Func<HttpRequestMessage> requestFactory, string filePath,
            IHttpRequestOptions options = null, CancellationToken ct = default)
        {
            if (null == service) throw new ArgumentNullException(nameof(service));
            if (null == requestFactory) throw new ArgumentNullException(nameof(requestFactory));
            if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentNullException(nameof(filePath));

            var fullPath = Path.GetFullPath(filePath);
            var tempPath = fullPath + ".partial";

            try
            {
                await service.DownloadAsync(requestFactory,
                    token => Task.FromResult<Stream>(new FileStream(tempPath, FileMode.Create,
                        FileAccess.Write, FileShare.None, FileBufferSize, useAsync: true)),
                    options, ct).ConfigureAwait(false);

                MoveIntoPlace(tempPath, fullPath);
            }
            catch (Exception)
            {
                TryDeleteFile(tempPath);
                throw;
            }
        }

        /// <summary>
        /// Downloads a file and uploads it to another endpoint in a single streaming pass
        /// using <see cref="HttpService.Default"/> (see <see cref="IHttpService.ForwardFileAsync"/>).
        /// </summary>
        public static Task ForwardFileAsync(this Func<HttpRequestMessage> downloadRequestFactory,
            Func<HttpRequestMessage> uploadRequestFactory, ForwardFileSettings settings,
            CancellationToken ct = default)
        {
            return HttpService.Default.ForwardFileAsync(downloadRequestFactory, uploadRequestFactory,
                settings, ct);
        }


        /// <summary>
        /// Creates a new <see cref="HttpRequestMessage"/> with default config values.
        /// </summary>
        /// <param name="method">HTTP method to use</param>
        /// <param name="url">endpoint url</param>
        /// <remarks>The request asks for GZip/Deflate compressed responses (Accept-Encoding),
        /// so the handler of the <see cref="HttpClient"/> that sends it must decompress them
        /// (AutomaticDecompression = GZip | Deflate). The built-in <see cref="HttpService.Default"/>
        /// does; for a supplied client or handler it is the caller's responsibility, otherwise
        /// response strings and downloaded files contain compressed bytes.</remarks>
        [DebuggerHidden]
        [DebuggerStepThrough]
        public static HttpRequestMessage NewRequest(HttpMethod method, string url)
        {
            var result = new HttpRequestMessage(method, url);

            //result.Headers.Host = HostHeader;
            result.Headers.Connection.Clear();
            result.Headers.Connection.Add("keep-alive");

            result.Headers.UserAgent.Clear();
            result.Headers.UserAgent.Add(new ProductInfoHeaderValue("Mozilla", "5.0"));
            result.Headers.UserAgent.Add(new ProductInfoHeaderValue("AppleWebKit", "537.36"));
            result.Headers.UserAgent.Add(new ProductInfoHeaderValue("Chrome", "75.0.3770.100"));
            result.Headers.UserAgent.Add(new ProductInfoHeaderValue("Safari", "537.36"));
            result.Headers.UserAgent.Add(new ProductInfoHeaderValue("OPR", "62.0.3331.99"));

            result.Headers.AcceptEncoding.Clear();
            result.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
            result.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("deflate"));

            result.Headers.AcceptLanguage.Clear();
            result.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue("en-US"));
            result.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue("en", 0.9));
            result.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue("lt", 0.8));

            result.Headers.CacheControl = new CacheControlHeaderValue()
            {
                MaxAge = new TimeSpan(0)
            };

            return result;
        }

        /// <summary>
        /// Adds cookies to the request (merged into an existing Cookie header if any).
        /// </summary>
        /// <param name="request">an http request to add the cookies for</param>
        /// <param name="cookies">cookies to add (Key - cookie name; Value - cookie value)</param>
        /// <returns><paramref name="request"/> for method chaining</returns>
        public static HttpRequestMessage AddCookies(this HttpRequestMessage request,
            IDictionary<string, string> cookies)
        {
            if (null == request) throw new ArgumentNullException(nameof(request));

            if (null == cookies || cookies.Count < 1) return request;

            var newCookies = string.Join("; ", cookies
                .Where(c => !string.IsNullOrEmpty(c.Key))
                .Select(c => $"{c.Key}={c.Value}"));
            if (newCookies.Length < 1) return request;

            if (request.Headers.TryGetValues("Cookie", out var existing))
            {
                newCookies = string.Join("; ", existing.Concat(new[] { newCookies }));
                request.Headers.Remove("Cookie");
            }

            request.Headers.TryAddWithoutValidation("Cookie", newCookies);

            return request;
        }

        /// <summary>
        /// Adds an Origin header.
        /// </summary>
        /// <param name="request">request to add the header for</param>
        /// <param name="originUrl">header value to add</param>
        /// <returns><paramref name="request"/> for method chaining</returns>
        public static HttpRequestMessage AddOriginHeader(this HttpRequestMessage request,
            string originUrl)
        {
            if (null == request) throw new ArgumentNullException(nameof(request));
            if (string.IsNullOrWhiteSpace(originUrl)) throw new ArgumentNullException(nameof(originUrl));

            request.Headers.Add("Origin", originUrl);

            return request;
        }

        /// <summary>
        /// Adds a custom header. Content headers (Content-Type, Content-Language, etc.)
        /// are added to the request content, so set the content first.
        /// </summary>
        /// <param name="request">request to add the header for</param>
        /// <param name="headerName">header name to add</param>
        /// <param name="headerValue">header value to add</param>
        /// <returns><paramref name="request"/> for method chaining</returns>
        public static HttpRequestMessage AddCustomHeader(this HttpRequestMessage request,
            string headerName, string headerValue)
        {
            if (null == request) throw new ArgumentNullException(nameof(request));
            if (string.IsNullOrWhiteSpace(headerName)) throw new ArgumentNullException(nameof(headerName));

            if (request.Headers.TryAddWithoutValidation(headerName, headerValue)) return request;

            if (null != request.Content &&
                request.Content.Headers.TryAddWithoutValidation(headerName, headerValue)) return request;

            throw new InvalidOperationException(null == request.Content
                ? $"Header '{headerName}' cannot be added: it is either a content header and the request has no content (set the content first), or the header name is invalid."
                : $"Header '{headerName}' cannot be added: the header name is invalid.");
        }

        /// <summary>
        /// Converts parameters into content formatted as application/x-www-form-urlencoded.
        /// </summary>
        /// <param name="parameters">parameters to add (Key - name, Value - value)</param>
        /// <returns>content with the <paramref name="parameters"/></returns>
        public static FormUrlEncodedContent ToFormUrlEncodedContent(
            this IEnumerable<KeyValuePair<string, string>> parameters)
        {
            if (null == parameters) throw new ArgumentNullException(nameof(parameters));

            var list = parameters.ToList();
            if (list.Count < 1) throw new ArgumentException("No parameters specified.",
                nameof(parameters));

            return new FormUrlEncodedContent(list);
        }


        /// <summary>
        /// Moves the downloaded file into place without losing an existing file if the move fails.
        /// </summary>
        private static void MoveIntoPlace(string tempPath, string fullPath)
        {
            if (!File.Exists(fullPath))
            {
                File.Move(tempPath, fullPath);
                return;
            }

            try
            {
                File.Replace(tempPath, fullPath, null);
            }
            catch (PlatformNotSupportedException)
            {
                File.Delete(fullPath);
                File.Move(tempPath, fullPath);
            }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception)
            {
                // best effort
            }
        }
    }
}
