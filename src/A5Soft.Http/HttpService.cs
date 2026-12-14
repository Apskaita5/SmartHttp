using A5Soft.Http.Diagnostics.Context;
using A5Soft.Http.Diagnostics.Throttling;
using A5Soft.Http.Internal;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace A5Soft.Http
{
    /// <summary>
    /// Executes http requests with retries, throttling, status code translation, logging hooks
    /// and uniform error handling.
    /// </summary>
    /// <remarks>
    /// <para><b>Usage rules</b></para>
    /// <list type="number">
    /// <item><description>Every <see cref="HttpService"/> must be a singleton for the life of the application.
    /// Each instance holds its own <see cref="HttpClient"/> connection pool and its own throttling state;
    /// creating instances per call or per operation exhausts sockets (connections stay in TIME_WAIT)
    /// and splits throttling budgets, so a server's limits are exceeded.</description></item>
    /// <item><description>Use the static <see cref="Default"/> service (through the <see cref="Http"/> methods)
    /// unless a specific host needs a special client (client certificate, proxy, timeout).
    /// Configuration common to all hosts (the handler, the client's default request headers
    /// such as Expect: 100-continue, default options, throttle rules and advisors) is set once at startup with
    /// <see cref="ConfigureDefault(HttpClient, IHttpRequestOptions, IHttpThrottleRuleProvider, IReadOnlyDictionary{string, IHttpThrottleAdvisor})"/>,
    /// <see cref="ConfigureThrottling(IHttpThrottleRuleProvider)"/> and
    /// <see cref="ConfigureThrottleAdvisor(string, IHttpThrottleAdvisor)"/>, not by creating new services.</description></item>
    /// </list>
    /// <para>Throttling state (pauses, rate budgets, temporary rates) belongs to a service instance.
    /// Two services calling the same host do not share it; with the rules above that does not happen.</para>
    /// <para>On .NET Core / .NET 5+ supply an <see cref="HttpClient"/> that uses
    /// a SocketsHttpHandler with PooledConnectionLifetime set (e.g. 2 minutes), so that DNS changes are
    /// picked up.</para>
    /// <para>A supplied handler must decompress responses (AutomaticDecompression = GZip | Deflate),
    /// because requests made by <see cref="Http.NewRequest"/> ask for compressed responses;
    /// without it response strings and downloaded files would contain compressed bytes.</para>
    /// <para>The built-in <see cref="Default"/> service uses an HttpClientHandler without cookie handling,
    /// with GZip/Deflate decompression and without automatic redirects: redirects (3xx) are returned, not
    /// followed (add the 3xx codes to <see cref="IHttpRequestOptions.ExpectedOkStatusCodes"/> and use
    /// <see cref="HttpResponse.GetRedirectLocation"/>, or supply a handler that follows them). On Mono based
    /// runtimes it also limits the connection lifetime and raises the connection limit per server via
    /// ServicePointManager (no effect on .NET Core / .NET 5+).</para>
    /// </remarks>
    public sealed class HttpService : IHttpService
    {
        private const string DefaultFileName = "file";

        private readonly HttpClient _client;
        private readonly IHttpRequestOptions _defaultOptions;
        private readonly bool _useServicePointDnsFallback;
        private readonly KeyedHttpThrottle _throttle;


        /// <summary>
        /// Creates a new http service that uses the client specified. Create it only for a host that needs
        /// a special client, and keep it as a singleton; otherwise use <see cref="Default"/> (see the class remarks).
        /// </summary>
        /// <param name="client">an http client to use (not disposed by the service); its handler
        /// must decompress GZip/Deflate responses</param>
        /// <param name="defaultOptions">default request options, used when a request
        /// does not specify its own (null - <see cref="HttpRequestOptions"/> defaults)</param>
        /// <param name="throttleRules">the throttle rules (null - <see cref="HttpThrottleRule.Default"/> for all hosts)</param>
        /// <param name="throttleAdvisors">throttle advisors for problematic hosts (key: base URL, e.g.
        /// "https://api.example.com"); other hosts use <see cref="ServerSignalsThrottleAdvisor"/></param>
        public HttpService(HttpClient client, IHttpRequestOptions defaultOptions = null,
            IHttpThrottleRuleProvider throttleRules = null,
            IReadOnlyDictionary<string, IHttpThrottleAdvisor> throttleAdvisors = null)
            : this(client, defaultOptions, throttleRules, throttleAdvisors, false) { }

        private HttpService(HttpClient client, IHttpRequestOptions defaultOptions,
            IHttpThrottleRuleProvider throttleRules, IReadOnlyDictionary<string, IHttpThrottleAdvisor> throttleAdvisors,
            bool useServicePointDnsFallback)
        {
            _client = client ?? throw new ArgumentNullException(nameof(client));
            _defaultOptions = defaultOptions ?? new HttpRequestOptions();
            _useServicePointDnsFallback = useServicePointDnsFallback;
            _throttle = new KeyedHttpThrottle(throttleRules, throttleAdvisors);
        }


        /// <summary>
        /// Gets the request options used when a request does not specify its own.
        /// </summary>
        public IHttpRequestOptions DefaultOptions => _defaultOptions;


        /// <inheritdoc />
        public Task<HttpResponse> SendAsync(Func<HttpRequestMessage> requestFactory,
            IHttpRequestOptions options = null, CancellationToken ct = default)
        {
            if (null == requestFactory) throw new ArgumentNullException(nameof(requestFactory));

            return ExecuteAsync<HttpResponse>(HttpOperationKind.Send, requestFactory,
                HttpCompletionOption.ResponseContentRead,
                (response, attempt, token) => ReadHttpResponseAsync(response, attempt),
                options ?? _defaultOptions, ct);
        }

        /// <inheritdoc />
        public Task<T> SendAsync<T>(Func<HttpRequestMessage> requestFactory,
            Func<HttpResponseMessage, CancellationToken, Task<T>> readResponse,
            IHttpRequestOptions options = null, CancellationToken ct = default)
        {
            if (null == requestFactory) throw new ArgumentNullException(nameof(requestFactory));
            if (null == readResponse) throw new ArgumentNullException(nameof(readResponse));

            return ExecuteAsync<T>(HttpOperationKind.SendCustom, requestFactory,
                HttpCompletionOption.ResponseHeadersRead,
                async (response, attempt, token) =>
                {
                    await WrapContentForIdleTimeoutAsync(response, attempt.Options.ReadIdleTimeout)
                        .ConfigureAwait(false);
                    return await readResponse(response, token).ConfigureAwait(false);
                },
                options ?? _defaultOptions, ct);
        }

        /// <inheritdoc />
        public Task DownloadAsync(Func<HttpRequestMessage> requestFactory,
            Func<CancellationToken, Task<Stream>> openTarget,
            IHttpRequestOptions options = null, CancellationToken ct = default)
        {
            if (null == requestFactory) throw new ArgumentNullException(nameof(requestFactory));
            if (null == openTarget) throw new ArgumentNullException(nameof(openTarget));

            return ExecuteAsync<bool>(HttpOperationKind.Download, requestFactory,
                HttpCompletionOption.ResponseHeadersRead,
                (response, attempt, token) => CopyToTargetAsync(response, attempt, openTarget, token),
                options ?? _defaultOptions, ct);
        }

        /// <inheritdoc />
        public async Task ForwardFileAsync(Func<HttpRequestMessage> downloadRequestFactory,
            Func<HttpRequestMessage> uploadRequestFactory, ForwardFileSettings settings,
            CancellationToken ct = default)
        {
            if (null == downloadRequestFactory) throw new ArgumentNullException(nameof(downloadRequestFactory));
            if (null == uploadRequestFactory) throw new ArgumentNullException(nameof(uploadRequestFactory));
            if (null == settings) throw new ArgumentNullException(nameof(settings));

            var forward = settings.Resolve();
            var downloadOptions = settings.DownloadOptions ?? _defaultOptions;
            var uploadOptions = settings.UploadOptions ?? _defaultOptions;
            var operationLogger = downloadOptions.Logger ?? uploadOptions.Logger;

            ct.ThrowIfCancellationRequested();

            var operation = new HttpOperationContext(HttpOperationKind.Forward);
            var notBefore = DateTimeOffset.UtcNow;

            try
            {
                for (var attemptNumber = 0; ; attemptNumber++)
                {
                    ct.ThrowIfCancellationRequested();

                    HttpAttemptContext download;
                    HttpAttemptContext upload = null;

                    using (var downloadRequest = downloadRequestFactory())
                    {
                        if (null == downloadRequest) throw new InvalidOperationException(
                            "Download request factory returned null request.");

                        var downloadUri = downloadRequest.GetEffectiveUri(_client.BaseAddress);
                        if (0 == attemptNumber && null != downloadUri) EnsureServicePointConfigured(downloadUri);

                        download = operation.StartAttempt(attemptNumber, HttpRequestLeg.Download,
                            downloadRequest.Method, downloadUri, downloadOptions, notBefore);
                        var downloadSampled = downloadOptions.Logger.IsSampled();

                        using (var downloadLease = await _throttle.TryAcquireAsync(download, ct)
                            .ConfigureAwait(false))
                        {
                            if (null != downloadLease)
                            {
                                try
                                {
                                    download.Sent();
                                    using (var downloadResponse = await _client.SendAsync(downloadRequest,
                                        HttpCompletionOption.ResponseHeadersRead, downloadLease.Token)
                                        .ConfigureAwait(false))
                                    {
                                        download.HeadersReceived(downloadResponse,
                                            downloadOptions.TranslateStatus(downloadResponse.StatusCode),
                                            null != downloadOptions.Logger);

                                        if (!download.IsExpectedStatus)
                                        {
                                            download.ErrorResponse = await downloadResponse.Content
                                                .TryReadErrorResponseAsync(downloadOptions, downloadLease.Token)
                                                .ConfigureAwait(false);
                                            download.Complete(HttpOutcome.StatusFailure(download.IsTransientStatus));
                                        }
                                        else
                                        {
                                            // the transfer happens while the upload is sent and is covered by its
                                            // timeouts; the slot is freed so that a shared key cannot deadlock
                                            downloadLease.StopTimeout();
                                            downloadLease.ReleaseSlot();

                                            upload = await ForwardDownloadAsync(downloadResponse, download,
                                                uploadRequestFactory, forward, uploadOptions, attemptNumber, ct)
                                                .ConfigureAwait(false);

                                            // the download leg succeeded unless the MIME type was rejected
                                            // or the download broke during the upload
                                            download.Complete(HttpOutcome.Success());
                                        }
                                    }
                                }
                                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                                {
                                    download.Complete(HttpOutcome.Cancelled());
                                    throw;
                                }
                                catch (Exception ex) when (HttpExceptionClassifier.IsNetworkException(ex))
                                {
                                    // upload failures are handled in UploadAsync: this is the download
                                    download.Complete(HttpOutcome.NetworkFailure(ex, downloadOptions));
                                }
                                finally
                                {
                                    if (null != download.Outcome)
                                    {
                                        await download.CaptureDetailsIfNeededAsync(downloadRequest, downloadSampled)
                                            .ConfigureAwait(false);
                                        downloadLease.Complete(download);
                                    }
                                }
                            }
                        }
                    }

                    if (download.Outcome.IsSuccess && true == upload?.Outcome?.IsSuccess)
                    {
                        operation.FinishOperation(operationLogger, true);
                        return;
                    }

                    // the caller cancellation wins over any failure
                    ct.ThrowIfCancellationRequested();

                    // decide by the leg that failed: the download (incl. broken during the upload) or the upload
                    var failed = download.Outcome.IsSuccess ? upload ?? download : download;
                    var delay = failed.Options.GetRetryPolicy().GetRetryDelay(failed);
                    failed.SetDecision(delay);
                    operation.LogPendingAttempts();

                    if (null == delay)
                    {
                        operation.FinishOperation(operationLogger, false);
                        throw new HttpException(failed, GetRetryNoSoonerThan(failed));
                    }

                    notBefore = DateTimeOffset.UtcNow + delay.Value;
                }
            }
            catch (Exception)
            {
                // a final failure is already logged; cancellation or a programming error: the operation broke off
                operation.FinishOperation(operationLogger, false);
                throw;
            }
        }

        #region Static configuration

        private static readonly object DefaultLock = new object();
        private static HttpService _default;

        /// <summary>
        /// Gets the default service used by the static <see cref="Http"/> methods.
        /// Created on first use unless configured by
        /// <see cref="ConfigureDefault(HttpClient, IHttpRequestOptions, IHttpThrottleRuleProvider, IReadOnlyDictionary{string, IHttpThrottleAdvisor})"/>.
        /// </summary>
        public static HttpService Default
        {
            get
            {
                var current = Volatile.Read(ref _default);
                if (null != current) return current;

                lock (DefaultLock)
                {
                    if (null == _default) Volatile.Write(ref _default, CreateBuiltInDefault());
                    return _default;
                }
            }
        }

        /// <summary>
        /// Replaces the <see cref="Default"/> service with one that uses the handler specified.
        /// Call once at application startup, before the first request: the previous default service is not
        /// disposed, and its throttling state (pauses, temporary rates) is not carried over.
        /// </summary>
        /// <param name="handler">an http message handler to use (owned by the new default client);
        /// must decompress GZip/Deflate responses</param>
        /// <param name="defaultOptions">default request options (null - <see cref="HttpRequestOptions"/> defaults)</param>
        /// <param name="throttleRules">the throttle rules (null - <see cref="HttpThrottleRule.Default"/> for all hosts)</param>
        /// <param name="throttleAdvisors">throttle advisors for problematic hosts (key: base URL)</param>
        public static void ConfigureDefault(HttpMessageHandler handler, IHttpRequestOptions defaultOptions = null,
            IHttpThrottleRuleProvider throttleRules = null,
            IReadOnlyDictionary<string, IHttpThrottleAdvisor> throttleAdvisors = null)
        {
            if (null == handler) throw new ArgumentNullException(nameof(handler));

            ConfigureDefault(new HttpClient(handler, disposeHandler: true), defaultOptions, throttleRules,
                throttleAdvisors);
        }

        /// <summary>
        /// Replaces the <see cref="Default"/> service with one that uses the client specified.
        /// Call once at application startup, before the first request: the previous default service is not
        /// disposed, and its throttling state (pauses, temporary rates) is not carried over.
        /// </summary>
        /// <param name="client">an http client to use; its handler must decompress GZip/Deflate responses</param>
        /// <param name="defaultOptions">default request options (null - <see cref="HttpRequestOptions"/> defaults)</param>
        /// <param name="throttleRules">the throttle rules (null - <see cref="HttpThrottleRule.Default"/> for all hosts)</param>
        /// <param name="throttleAdvisors">throttle advisors for problematic hosts (key: base URL)</param>
        public static void ConfigureDefault(HttpClient client, IHttpRequestOptions defaultOptions = null,
            IHttpThrottleRuleProvider throttleRules = null,
            IReadOnlyDictionary<string, IHttpThrottleAdvisor> throttleAdvisors = null)
        {
            if (null == client) throw new ArgumentNullException(nameof(client));

            var service = new HttpService(client, defaultOptions, throttleRules, throttleAdvisors, false);
            lock (DefaultLock) Volatile.Write(ref _default, service);
        }

        /// <summary>
        /// Sets the throttle rules of the <see cref="Default"/> service without replacing its client or options.
        /// Intended for application startup; it can also be called later (e.g. to switch providers), in which case
        /// the current throttling state is kept and each host picks up its new rule with its next request.
        /// </summary>
        /// <param name="rules">the throttle rules (null - <see cref="HttpThrottleRule.Default"/> for all hosts)</param>
        public static void ConfigureThrottling(IHttpThrottleRuleProvider rules)
        {
            Default._throttle.SetRules(rules);
        }

        /// <summary>
        /// Sets fixed throttle rules of the <see cref="Default"/> service (see
        /// <see cref="ConfigureThrottling(IHttpThrottleRuleProvider)"/>).
        /// </summary>
        /// <param name="rules">the throttle rules</param>
        public static void ConfigureThrottling(params HttpThrottleRule[] rules)
        {
            ConfigureThrottling(new StaticHttpThrottleRuleProvider(rules));
        }

        /// <summary>
        /// Registers a throttle advisor for one host of the <see cref="Default"/> service (null removes it).
        /// All other hosts keep the default <see cref="ServerSignalsThrottleAdvisor"/>. Intended for problematic
        /// servers; derive from <see cref="ServerSignalsThrottleAdvisor"/> to keep obeying server instructions.
        /// </summary>
        /// <param name="baseUrl">the host, e.g. "https://api.example.com"</param>
        /// <param name="advisor">the advisor; null - back to the default advisor</param>
        public static void ConfigureThrottleAdvisor(string baseUrl, IHttpThrottleAdvisor advisor)
        {
            Default._throttle.SetAdvisor(baseUrl, advisor);
        }

        private static HttpService CreateBuiltInDefault()
        {
            var handler = new HttpClientHandler
            {
                UseCookies = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                AllowAutoRedirect = false
            };

            return new HttpService(new HttpClient(handler, disposeHandler: true),
                null, null, null,
                useServicePointDnsFallback: !IsModernDotNet());
        }

        private static bool IsModernDotNet()
        {
            var description = RuntimeInformation.FrameworkDescription ?? string.Empty;

            if (description.StartsWith(".NET Core", StringComparison.OrdinalIgnoreCase)) return true;

            // ".NET 5.0.0", ".NET 8.0.1", etc. (".NET Framework" and "Mono" are not)
            return description.StartsWith(".NET ", StringComparison.OrdinalIgnoreCase)
                && description.Length > 5 && char.IsDigit(description[5]);
        }

        #endregion

        #region Internal workflow methods

        private async Task<T> ExecuteAsync<T>(HttpOperationKind kind, Func<HttpRequestMessage> requestFactory,
            HttpCompletionOption completionOption,
            Func<HttpResponseMessage, HttpAttemptContext, CancellationToken, Task<T>> onExpectedStatus,
            IHttpRequestOptions options, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();

            var operation = new HttpOperationContext(kind);
            var notBefore = DateTimeOffset.UtcNow;

            try
            {
                for (var attemptNumber = 0; ; attemptNumber++)
                {
                    ct.ThrowIfCancellationRequested();

                    HttpAttemptContext attempt;
                    var value = default(T);

                    using (var request = requestFactory())
                    {
                        if (null == request) throw new InvalidOperationException(
                            "Request factory returned null request.");

                        var uri = request.GetEffectiveUri(_client.BaseAddress);
                        if (0 == attemptNumber && null != uri) EnsureServicePointConfigured(uri);

                        attempt = operation.StartAttempt(attemptNumber, HttpRequestLeg.Single, request.Method, uri,
                            options, notBefore);
                        var sampled = options.Logger.IsSampled();

                        // null: rejected by the throttle, the outcome is Throttled
                        using (var lease = await _throttle.TryAcquireAsync(attempt, ct).ConfigureAwait(false))
                        {
                            if (null != lease)
                            {
                                try
                                {
                                    attempt.Sent();
                                    using (var response = await _client.SendAsync(request, completionOption, lease.Token)
                                        .ConfigureAwait(false))
                                    {
                                        attempt.HeadersReceived(response, options.TranslateStatus(response.StatusCode),
                                            null != options.Logger);

                                        if (attempt.IsExpectedStatus)
                                        {
                                            value = await onExpectedStatus(response, attempt, lease.Token)
                                                .ConfigureAwait(false);
                                            attempt.Complete(HttpOutcome.Success());   // unless the handler set a failure
                                        }
                                        else
                                        {
                                            attempt.ErrorResponse = await response.Content
                                                .TryReadErrorResponseAsync(options, lease.Token)
                                                    .ConfigureAwait(false);
                                            attempt.Complete(HttpOutcome.StatusFailure(attempt.IsTransientStatus));
                                        }
                                    }
                                }
                                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                                {
                                    attempt.Complete(HttpOutcome.Cancelled());
                                    throw;
                                }
                                catch (TargetStreamException ex)
                                {
                                    attempt.Complete(HttpOutcome.TargetFailure(ex.InnerException));
                                }
                                catch (Exception ex) when (HttpExceptionClassifier.IsNetworkException(ex))
                                {
                                    attempt.Complete(HttpOutcome.NetworkFailure(ex, options));
                                }
                                finally
                                {
                                    if (null != attempt.Outcome)
                                    {
                                        await attempt.CaptureDetailsIfNeededAsync(request, sampled)
                                            .ConfigureAwait(false);
                                        lease.Complete(attempt);
                                    }
                                }
                            }
                        }
                    }

                    if (attempt.Outcome.IsSuccess)
                    {
                        operation.FinishOperation(options.Logger, true);
                        return value;
                    }

                    // the caller cancellation wins over any failure
                    ct.ThrowIfCancellationRequested();

                    var delay = options.GetRetryPolicy().GetRetryDelay(attempt);
                    attempt.SetDecision(delay);
                    operation.LogPendingAttempts();

                    if (null == delay)
                    {
                        operation.FinishOperation(options.Logger, false);
                        throw new HttpException(attempt, GetRetryNoSoonerThan(attempt));
                    }

                    notBefore = DateTimeOffset.UtcNow + delay.Value;
                }
            }
            catch (Exception)
            {
                // a final failure is already logged; cancellation or a programming error: the operation broke off
                operation.FinishOperation(options.Logger, false);
                throw;
            }
        }

        /// <summary>
        /// The MIME check and the upload of a file forwarding attempt; returns the upload context
        /// (null if the MIME type was rejected). Sets the download's outcome if the download fails.
        /// </summary>
        private async Task<HttpAttemptContext> ForwardDownloadAsync(HttpResponseMessage downloadResponse,
            HttpAttemptContext download, Func<HttpRequestMessage> uploadRequestFactory,
            ResolvedForwardSettings forward, IHttpRequestOptions uploadOptions, int attemptNumber, CancellationToken ct)
        {
            var contentHeaders = downloadResponse.Content.Headers;

            var mediaType = contentHeaders.ContentType.ResolveMediaType(
                forward.DefaultMediaType, forward.AllowedMimeTypes, out var rejection);
            if (null == mediaType)
            {
                // a rejected text response is usually an error or login page, worth reporting
                if (contentHeaders.ContentType.IsTextual())
                    download.ErrorResponse = await downloadResponse.Content
                        .TryReadErrorResponseAsync(download.Options, ct).ConfigureAwait(false);
                download.Complete(HttpOutcome.ContentTypeRejected(rejection));
                return null;
            }

            if (!forward.AllowChunkedTransfer && !contentHeaders.ContentLength.HasValue)
                throw new InvalidOperationException(
                    $"The download response has no Content-Length and a chunked transfer is not allowed (see {nameof(ForwardFileSettings)}.{nameof(ForwardFileSettings.AllowChunkedTransfer)}). Url: {download.Url}");

            var fileName = forward.UploadMode == UploadMode.Multipart
                ? contentHeaders.ContentDisposition.ResolveDownloadedFileName(forward.MultipartFileName,
                    download.Url.Url) ?? DefaultFileName
                : null;

            using (var uploadRequest = uploadRequestFactory())
            {
                if (null == uploadRequest) throw new InvalidOperationException(
                    "Upload request factory returned null request.");

                var uploadUri = uploadRequest.GetEffectiveUri(_client.BaseAddress);
                if (0 == attemptNumber && null != uploadUri) EnsureServicePointConfigured(uploadUri);

                var upload = download.Operation.StartAttempt(attemptNumber, HttpRequestLeg.Upload,
                    uploadRequest.Method, uploadUri, uploadOptions, DateTimeOffset.UtcNow);

                var source = new ResponseReadStream(
                    await downloadResponse.Content.ReadAsStreamAsync().ConfigureAwait(false),
                    download.Options.ReadIdleTimeout);
                AttachFileContent(uploadRequest, source.CreateFileContent(mediaType, contentHeaders.ContentLength),
                    forward.UploadMode, forward.MultipartFieldName, fileName);

                await UploadAsync(uploadRequest, upload, download, source, ct).ConfigureAwait(false);
                return upload;
            }
        }

        /// <summary>
        /// Sends the upload of a file forwarding attempt and sets its outcome (and the download's outcome
        /// if the download broke while it was being uploaded).
        /// </summary>
        private async Task UploadAsync(HttpRequestMessage request, HttpAttemptContext upload,
            HttpAttemptContext download, ResponseReadStream source, CancellationToken ct)
        {
            var options = upload.Options;
            var sampled = options.Logger.IsSampled();

            using (var lease = await _throttle.TryAcquireAsync(upload, ct).ConfigureAwait(false))
            {
                if (null == lease) return;            // rejected: the outcome is Throttled

                try
                {
                    upload.Sent();
                    using (var response = await _client.SendAsync(request, HttpCompletionOption.ResponseContentRead,
                        lease.Token).ConfigureAwait(false))
                    {
                        upload.HeadersReceived(response, options.TranslateStatus(response.StatusCode),
                            null != options.Logger);

                        if (upload.IsExpectedStatus)
                        {
                            var body = await response.Content.ReadBodyAsStringAsync(options.ResponseEncoding,
                                upload.Url.Url).ConfigureAwait(false);
                            upload.ResponseBodyText = body;

                            if (options.TryTranslateHttpStatusCode(response.StatusCode, body, out var updatedStatus))
                                upload.SetTranslatedStatus(updatedStatus);

                            if (upload.IsExpectedStatus)
                            {
                                upload.Complete(HttpOutcome.Success());
                            }
                            else
                            {
                                upload.ErrorResponse = body;
                                upload.Complete(HttpOutcome.StatusFailure(upload.IsTransientStatus));
                            }
                        }
                        else
                        {
                            upload.ErrorResponse = await response.Content
                                .TryReadErrorResponseAsync(options, lease.Token).ConfigureAwait(false);
                            upload.Complete(HttpOutcome.StatusFailure(upload.IsTransientStatus));
                        }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    upload.Complete(HttpOutcome.Cancelled());
                    throw;
                }
                catch (Exception ex) when (HttpExceptionClassifier.IsNetworkException(ex))
                {
                    if (null != source.ReadFailure)
                    {
                        // the download broke while it was being uploaded: a download failure,
                        // not the upload server's fault
                        download.Complete(HttpOutcome.NetworkFailure(source.ReadFailure, download.Options));
                        upload.Complete(HttpOutcome.Interrupted(download));
                    }
                    else
                    {
                        upload.Complete(HttpOutcome.NetworkFailure(ex, options));
                    }
                }
                finally
                {
                    if (null != upload.Outcome)
                    {
                        await upload.CaptureDetailsIfNeededAsync(request, sampled)
                            .ConfigureAwait(false);
                        lease.Complete(upload);
                    }
                }
            }
        }

        private static async Task<HttpResponse> ReadHttpResponseAsync(HttpResponseMessage response,
            HttpAttemptContext attempt)
        {
            var options = attempt.Options;
            var body = await response.Content.ReadBodyAsStringAsync(options.ResponseEncoding, attempt.Url.Url)
                .ConfigureAwait(false);
            attempt.ResponseBodyText = body;

            if (options.TryTranslateHttpStatusCode(response.StatusCode, body, out var updatedStatus))
            {
                attempt.SetTranslatedStatus(updatedStatus);
                if (!attempt.IsExpectedStatus)
                {
                    attempt.ErrorResponse = body;
                    attempt.Complete(HttpOutcome.StatusFailure(attempt.IsTransientStatus));
                    return null;
                }
            }

            return new HttpResponse(response, body, (HttpStatusCode)attempt.Response.TranslatedStatusCode);
        }

        private static async Task<bool> CopyToTargetAsync(HttpResponseMessage response, HttpAttemptContext attempt,
            Func<CancellationToken, Task<Stream>> openTarget, CancellationToken ct)
        {
            var body = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using (var source = new ResponseReadStream(body, attempt.Options.ReadIdleTimeout))
            {
                await source.CopyToTargetAsync(openTarget, ct).ConfigureAwait(false);
            }

            return true;
        }

        #endregion

        #region Helpers

        /// <summary>
        /// Replaces the response content with one whose stream fails a read that receives no data
        /// for the idle timeout (the headers are kept).
        /// </summary>
        private static async Task WrapContentForIdleTimeoutAsync(HttpResponseMessage response, TimeSpan? idleTimeout)
        {
            if (null == response.Content || !idleTimeout.HasValue || idleTimeout.Value <= TimeSpan.Zero) return;

            var original = response.Content;
            var stream = await original.ReadAsStreamAsync().ConfigureAwait(false);
            var wrapped = new StreamContent(new ResponseReadStream(stream, idleTimeout));
            foreach (var header in original.Headers) wrapped.Headers.TryAddWithoutValidation(header.Key, header.Value);
            response.Content = wrapped;
        }

        /// <summary>
        /// The earliest time after which a new call makes sense: the latest of the server's Retry-After,
        /// the reset of an exhausted rate limit budget, the remaining pause of the throttle key and the
        /// throttle's estimate for a rejected request; null if the failure is not transient.
        /// </summary>
        private TimeSpan? GetRetryNoSoonerThan(HttpAttemptContext attempt)
        {
            if (null == attempt.Outcome || !attempt.Outcome.IsTransient) return null;

            TimeSpan? result = null;

            void Consider(TimeSpan? value)
            {
                if (value.HasValue && value.Value > TimeSpan.Zero && (!result.HasValue || value.Value > result.Value))
                    result = value;
            }

            var rateLimit = attempt.Response?.RateLimit;
            Consider(rateLimit?.RetryAfter);
            if (rateLimit?.Remaining == 0 && rateLimit.ResetUtc.HasValue)
                Consider(rateLimit.ResetUtc.Value - DateTimeOffset.UtcNow);
            Consider(_throttle.GetRemainingPause(attempt.ThrottleKey));
            Consider(attempt.ThrottleEstimate?.LowerBound);

            return result;
        }

        private static void AttachFileContent(HttpRequestMessage request, HttpContent fileContent,
            UploadMode mode, string fieldName, string fileName)
        {
            if (mode == UploadMode.Raw && null == request.Content)
            {
                request.Content = fileContent;
                return;
            }

            if (mode == UploadMode.Multipart && null == request.Content)
            {
                var multipart = new MultipartFormDataContent();
                multipart.Add(fileContent, fieldName, fileName);
                request.Content = multipart;
                return;
            }

            if (mode == UploadMode.Multipart && request.Content is MultipartFormDataContent existing)
            {
                existing.Add(fileContent, fieldName, fileName);
                return;
            }

            fileContent.Dispose();
            throw new InvalidOperationException(mode == UploadMode.Raw
                ? "The upload request must have no content in the raw upload mode."
                : "The upload request content must be null or MultipartFormDataContent in the multipart upload mode.");
        }

        #endregion

        #region DNS fallback

        private const int ServicePointLeaseTimeoutMs = 60 * 1000;
        private const int ServicePointConnectionLimit = 64;
        private readonly ConcurrentDictionary<string, bool> _configuredServicePoints =
            new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// https://blogs.msdn.microsoft.com/alazarev/2017/12/29/disposable-finalizers-and-httpclient/
        /// Only has effect on runtimes where HttpClientHandler uses ServicePointManager (Mono based):
        /// limits the connection lifetime (DNS changes) and raises the connection limit per server
        /// (the runtime default of 2 would queue parallel requests invisibly inside the handler).
        /// On .NET Core / .NET 5+ use SocketsHttpHandler.PooledConnectionLifetime instead.
        /// </summary>
        private void EnsureServicePointConfigured(Uri uri)
        {
            if (!_useServicePointDnsFallback) return;

            var key = uri.GetLeftPart(UriPartial.Authority);
            if (_configuredServicePoints.ContainsKey(key)) return;

            try
            {
                var servicePoint = ServicePointManager.FindServicePoint(uri);
                servicePoint.ConnectionLeaseTimeout = ServicePointLeaseTimeoutMs;
                if (servicePoint.ConnectionLimit < ServicePointConnectionLimit)
                    servicePoint.ConnectionLimit = ServicePointConnectionLimit;
            }
            catch (Exception)
            {
                // best effort, not supported on the runtime
            }

            _configuredServicePoints.TryAdd(key, true);     // a race only configures twice, harmlessly
        }

        #endregion
    }
}
