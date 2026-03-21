using A5Soft.SmartHttp.DTOs;
using A5Soft.SmartHttp.Options;
using A5Soft.SmartHttp.Persistence;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace A5Soft.SmartHttp
{
    // ═══════════════════════════════════════════════════════════════════════════
    //  AdaptiveRetryPolicy  (singleton-safe, encapsulates HttpClient)
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Singleton-safe HTTP client wrapper with adaptive retry, exponential backoff,
    /// decorrelated jitter, and a two-level circuit-breaker model.
    /// <para>
    /// <b>Designed as a DI singleton.</b>
    /// Encapsulates a single <see cref="HttpClient"/> backed by a
    /// <see cref="SocketsHttpHandler"/> configured for proper connection management
    /// and DNS reset.
    /// </para>
    /// <para>
    /// <b>Two-level circuit-breaking.</b>
    /// <list type="bullet">
    ///   <item>
    ///     <b>Host-level breaker</b> (<see cref="HostState.CircuitBreaker"/>): trips on
    ///     429, 502, 503, 504, and transport exceptions. These all indicate the origin
    ///     server is overloaded or unreachable — continuing to send any path would
    ///     be futile and potentially worsen the client's standing with the server.
    ///     A tripped host breaker blocks <em>all</em> paths on that origin.
    ///   </item>
    ///   <item>
    ///     <b>Path-level breaker</b> (<see cref="EndpointState.CircuitBreaker"/>): trips
    ///     on 500 only. A broken handler or a downstream dependency failure is
    ///     path-specific; isolating it prevents a bad <c>/v1/export</c> from
    ///     blocking a healthy <c>/v1/orders</c>.
    ///   </item>
    /// </list>
    /// Both breakers are checked at the start of every <see cref="ExecuteAsync"/> call,
    /// host first. Both are reset on a successful response.
    /// </para>
    /// <para>
    /// <b>Per-path learning and statistics.</b>
    /// <see cref="AdaptiveLearner"/> and <see cref="RetryStatistics"/> are maintained
    /// independently per <c>scheme://host[:port]/path</c> (query string excluded).
    /// This allows the EMA to converge on the optimal backoff for each endpoint
    /// independently, since cost profiles and rate-limit thresholds vary by path.
    /// </para>
    /// </summary>
    public sealed class AdaptiveRetryPolicy : IAsyncDisposable
    {
        #region Fields

        private readonly HttpClient _httpClient;
        private static readonly ConcurrentDictionary<string, string> _dnsDictionary =
            new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Host-level state (circuit breaker for 429 / gateway errors / transport),
        /// keyed by <c>scheme://host[:port]</c>. Shared across all paths on the same origin.
        /// </summary>
        private readonly ConcurrentDictionary<HostKey, HostState> _hostStates =
            new ConcurrentDictionary<HostKey, HostState>();

        /// <summary>
        /// Per-path state (learner, statistics, 500-only circuit breaker),
        /// keyed by <c>scheme://host[:port]/path</c>.
        /// </summary>
        private readonly ConcurrentDictionary<EndpointKey, EndpointState> _endpointStates =
            new ConcurrentDictionary<EndpointKey, EndpointState>();

        // ── policy configuration ──────────────────────────────────────────────

        /// <summary>Immutable options shared by all per-endpoint subsystem instances.</summary>
        private readonly RetryPolicyOptions _options;

        /// <summary>
        /// Optional persistence manager. <see langword="null"/> when no
        /// <see cref="IStatePersister"/> was provided (in-memory-only mode).
        /// </summary>
        private readonly PersistenceManager _persistence;

        #endregion

        /// <summary>
        /// Initialises the policy, creates the internal <see cref="System.Net.Http.HttpClient"/>,
        /// and optionally wires up persistence.
        /// </summary>
        /// <param name="options">
        /// Retry, learning, and circuit-breaker configuration.
        /// Defaults applied when <see langword="null"/>: 5 retries, 500 ms base,
        /// 30 000 ms max, 2× backoff multiplier.
        /// </param>
        /// <param name="persister">
        /// Optional storage backend for persisting per-endpoint state across restarts.
        /// When <see langword="null"/> the policy operates in-memory only.
        /// </param>
        /// <param name="persistenceOptions">
        /// Persistence tuning (auto-save interval, max state age).
        /// Ignored when <paramref name="persister"/> is <see langword="null"/>.
        /// </param>
        public AdaptiveRetryPolicy(
            RetryPolicyOptions options = null,
            IStatePersister persister = null,
            PersistenceOptions persistenceOptions = null)
        {
            _options = options ?? new RetryPolicyOptions();
            _httpClient = BuildHttpClient(_options);

            if (null != persister)
            {
                _persistence = new PersistenceManager(
                    persister,
                    stateFactory: ExportState,
                    stateApplier: ImportState,
                    persistenceOptions);
            }
        }

        /// <summary>
        /// Loads any previously persisted per-endpoint state and starts the background
        /// save timer. Must be called once at application startup before processing
        /// requests when persistence is enabled; a no-op otherwise.
        /// </summary>
        public async Task InitializeAsync(CancellationToken ct = default)
        {
            if (null != _persistence)
                await _persistence.InitializeAsync(ct);
        }

        // ── HttpClient factory ────────────────────────────────────────────────

        /// <summary>
        /// Constructs the long-lived <see cref="System.Net.Http.HttpClient"/> backed by
        /// an <see cref="HttpClientHandler"/>.
        /// <para>
        /// <b>.NET Standard 2.1 constraint.</b>
        /// <c>SocketsHttpHandler</c> (and its <c>PooledConnectionLifetime</c> property)
        /// is a .NET Core / .NET 5+ type not available in .NET Standard. DNS reset is
        /// therefore handled entirely via <see cref="ServicePointManager"/> in
        /// <see cref="EnsureDnsReset"/>: <see cref="ServicePoint.ConnectionLeaseTimeout"/>
        /// limits how long individual connections live, and
        /// <see cref="ServicePoint.ConnectionLimit"/> caps concurrent connections per host.
        /// Both are set once per host on first use.
        /// </para>
        /// </summary>
        private static HttpClient BuildHttpClient(RetryPolicyOptions options)
        {
            var handler = new HttpClientHandler
            {
                UseCookies = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                AllowAutoRedirect = false
            };

            return new HttpClient(handler)
            {
                Timeout = options.HttpClientTimeout
            };
        }

        // ── DNS reset ─────────────────────────────────────────────────────────

        /// <summary>
        /// Ensures that the <see cref="ServicePoint"/> for <paramref name="uri"/> has
        /// its <see cref="ServicePoint.ConnectionLeaseTimeout"/> and
        /// <see cref="ServicePoint.ConnectionLimit"/> configured on first use.
        /// <para>
        /// <b>Why this is necessary for a singleton <see cref="System.Net.Http.HttpClient"/>.</b>
        /// By default the .NET <see cref="ServicePointManager"/> caches TCP connections
        /// indefinitely. If DNS changes — e.g. a blue/green deployment rotates the IP
        /// behind a hostname — the singleton client will keep talking to the stale IP
        /// until all its connections are torn down. Setting
        /// <see cref="ServicePoint.ConnectionLeaseTimeout"/> forces every connection
        /// older than that interval to be closed after the current request completes,
        /// so the next request opens a fresh connection and resolves DNS again.
        /// </para>
        /// <para>
        /// <b>Connection limit.</b>
        /// <see cref="ServicePoint.ConnectionLimit"/> caps the number of concurrent
        /// connections to this host. The .NET default is 2 (inherited from HTTP/1.1
        /// spec), which is far too low for any production workload. We set it to
        /// <see cref="RetryPolicyOptions.MaxConnectionsPerServer"/> on first use.
        /// </para>
        /// <para>
        /// Both settings are idempotent and O(1) after the first call per host
        /// because <see cref="_dnsDictionary"/> short-circuits repeated lookups.
        /// </para>
        /// <para>
        /// Reference:
        /// https://blogs.msdn.microsoft.com/alazarev/2017/12/29/disposable-finalizers-and-httpclient/
        /// </para>
        /// </summary>
        [DebuggerHidden]
        [DebuggerStepThrough]
        private void EnsureDnsReset(Uri uri)
        {
            var port = uri.IsDefaultPort ? string.Empty : $":{uri.Port}";
            var baseUrl = $"{uri.Scheme}://{uri.Host}{port}";

            _dnsDictionary.GetOrAdd(baseUrl, _ =>
            {
                var sp = ServicePointManager.FindServicePoint(uri);

                // Force connections to be recycled after this interval, triggering
                // a fresh DNS lookup on the next request to this host.
                sp.ConnectionLeaseTimeout = _options.ConnectionLeaseTimeoutMs;

                // Raise the per-host connection cap above the HTTP/1.1 default of 2.
                sp.ConnectionLimit = _options.MaxConnectionsPerServer;

                return string.Empty;
            });
        }

        // ── execution ─────────────────────────────────────────────────────────

        /// <summary>
        /// Executes an HTTP request produced by <paramref name="requestFactory"/> with
        /// automatic per-endpoint adaptive retry, exponential backoff, decorrelated
        /// jitter, and circuit-breaking.
        /// <para>
        /// <b>Why <c>Func&lt;HttpRequestMessage&gt;</c> instead of
        /// <c>Func&lt;Task&lt;HttpResponseMessage&gt;&gt;</c>?</b>
        /// <see cref="HttpRequestMessage"/> is a single-use object: once it has been
        /// sent its content stream is consumed and it cannot be resent. By accepting
        /// a factory the policy can create a fresh <see cref="HttpRequestMessage"/>
        /// on each attempt, allowing requests with bodies to be retried correctly.
        /// The HTTP call itself (<see cref="HttpClient.SendAsync(HttpRequestMessage, CancellationToken)"/>)
        /// is always performed by the policy using its own <see cref="_httpClient"/>.
        /// </para>
        /// <para>
        /// <b>Endpoint key.</b> The URI is taken from the first <see cref="HttpRequestMessage"/>
        /// returned by <paramref name="requestFactory"/>. All retry attempts are assumed
        /// to target the same endpoint.
        /// </para>
        /// </summary>
        /// <param name="requestFactory">
        /// Factory invoked once per attempt to produce a fresh
        /// <see cref="HttpRequestMessage"/>. The returned message must have an
        /// absolute <see cref="HttpRequestMessage.RequestUri"/>.
        /// </param>
        /// <param name="ct">
        /// Token observed during both the HTTP send and the inter-retry delay.
        /// </param>
        /// <returns>
        /// The final <see cref="HttpResponseMessage"/>. Inspect
        /// <see cref="HttpResponseMessage.IsSuccessStatusCode"/> to determine the outcome.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when the first <see cref="HttpRequestMessage"/> has a null or
        /// relative <see cref="HttpRequestMessage.RequestUri"/>.
        /// </exception>
        /// <exception cref="CircuitBreakerOpenException">
        /// Thrown immediately when the endpoint's circuit is open.
        /// </exception>
        /// <exception cref="RetryExhaustedException">
        /// Thrown when all attempts resulted in transport-level exceptions.
        /// </exception>
        public async Task<HttpResponse> ExecuteAsync(
            Func<HttpRequestMessage> requestFactory,
            RequestOptions options = null, CancellationToken ct = default)
        {
            var firstRequest = requestFactory();
            var requestUri = firstRequest.RequestUri ?? throw new ArgumentException(
                "HttpRequestMessage.RequestUri must be an absolute URI.", nameof(requestFactory));

            // Resolve both keys and lazily create state buckets.
            var hostKey = HostKey.From(requestUri);
            var endpointKey = EndpointKey.From(requestUri);
            var host = _hostStates.GetOrAdd(hostKey, _ => new HostState(_options));
            var endpoint = _endpointStates.GetOrAdd(endpointKey, _ => new EndpointState(_options));

            EnsureDnsReset(requestUri);

            // ── dual circuit-breaker pre-check ────────────────────────────────
            // Host check first: a tripped host breaker means all paths on this
            // origin are blocked (rate limit exhausted, server down, network failure).
            host.CircuitBreaker.ThrowIfOpen();
            // Path check second: a broken handler on this specific route.
            endpoint.CircuitBreaker.ThrowIfOpen();

            var maxRetries = options?.MaxRetries ?? _options.MaxRetries;

            int attempt = 0;
            HttpRequestMessage currentRequest = firstRequest;
            Exception lastException = null;
            int? lastResponseStatusCode = null;
            string lastResponseBody;

            long start = 0;
            long end = 0;
            DateTime startTime = DateTime.Now;

            while (attempt <= maxRetries)
            {
                ct.ThrowIfCancellationRequested();

                start = Stopwatch.GetTimestamp();
                end = 0;
                startTime = DateTime.Now;

                try
                {
                    var response = await _httpClient.SendAsync(
                        currentRequest, HttpCompletionOption.ResponseContentRead, ct);

                    string responseContent;

                    var isSuccess = response.IsSuccessStatusCode ||
                        (options.RedirectIsValidResponse && response.StatusCode == HttpStatusCode.Found);
                    if (isSuccess)
                    {
                        responseContent = await response.ReadContentAsync(options?.ResponseEncoding, true);
                        end = Stopwatch.GetTimestamp();

                        // Success — reset both breakers and record the outcome.
                        host.CircuitBreaker.RecordSuccess();
                        endpoint.CircuitBreaker.RecordSuccess();
                        endpoint.Stats.RecordSuccess(attempt);
                        endpoint.Learner.RecordOutcome(attempt, true, null);
                        return new HttpResponse(responseContent, response.GetCookies(),
                            response.GetHeaders(), (int)response.StatusCode);
                    }

                    responseContent = await response.ReadContentAsync(options?.ResponseEncoding, false);

                    end = Stopwatch.GetTimestamp();

                    // ── route the failure to the correct circuit breaker ──────
                    //
                    // 429 / 502 / 503 / 504  →  host breaker
                    //   These indicate the server as a whole is overloaded or
                    //   unavailable; hammering any other path would be equally futile.
                    //
                    // 500  →  path breaker only
                    //   A broken handler is path-specific. Other paths on the same
                    //   host may still be healthy.
                    RecordCircuitBreakerFailure(host, endpoint, response.StatusCode);

                    var retryAfter = ExtractRetryAfter(response);
                    endpoint.Stats.RecordFailure(response.StatusCode, attempt);
                    endpoint.Learner.RecordOutcome(attempt, false, response.StatusCode);

                    if (!ShouldRetryResponse(response)) throw new HttpRequestException(endpoint.ToString(),
                        (int)response.StatusCode, responseContent, startTime, end - start);

                    if (attempt == maxRetries) throw new HttpRequestException(endpoint.ToString(),
                        (int)response.StatusCode, responseContent, startTime, end - start, maxRetries);

                    var delay = CalculateDelay(endpoint.Learner, attempt, retryAfter, response.StatusCode);
                    endpoint.Learner.TrackDelayUsed(attempt, delay);

                    Console.WriteLine(
                        $"[{endpointKey}] Retry {attempt + 1}/{maxRetries + 1} " +
                        $"— Status {(int)response.StatusCode}, waiting {delay.TotalMilliseconds:F0} ms");

                    await Task.Delay(delay, ct);
                }
                catch (HttpRequestException ex)
                {
                    // Transport failure (DNS, TCP, TLS) → host breaker only.
                    // The path breaker is not involved: we never received any HTTP response.
                    end = Stopwatch.GetTimestamp();
                    lastException = ex;
                    host.CircuitBreaker.RecordFailure();
                    endpoint.Stats.RecordException(attempt);
                    endpoint.Learner.RecordOutcome(attempt, false, null);

                    if (attempt == maxRetries) throw new HttpRequestException(endpoint.ToString(),
                        startTime, end - start, maxRetries, ex);

                    var delay = CalculateDelay(endpoint.Learner, attempt, null, null);
                    endpoint.Learner.TrackDelayUsed(attempt, delay);

                    Console.WriteLine(
                        $"[{endpointKey}] Retry {attempt + 1}/{maxRetries + 1} " +
                        $"— Exception: {ex.Message}, waiting {delay.TotalMilliseconds:F0} ms");

                    await Task.Delay(delay, ct);
                }
                catch (Exception ex)
                {
                    if (ex is HttpRequestException) throw;

                    // Other non transport failure (DNS, TCP, TLS). Cannot recover.
                    // The path breaker is not involved: we never received any HTTP response.
                    throw new HttpRequestException(endpoint.ToString(), startTime,
                        Stopwatch.GetTimestamp() - start, ex);
                }

                attempt++;

                if (attempt <= maxRetries)
                    currentRequest = requestFactory();
            }

            throw new InvalidOperationException(
                $"Impossible exception. [{endpointKey}] All {maxRetries} retries exhausted and went out of cycle.", lastException);
        }

        /// <summary>
        /// Routes a retryable HTTP failure to the correct circuit breaker(s).
        /// <list type="bullet">
        ///   <item>
        ///     <b>429, 502, 503, 504</b> → <paramref name="host"/> breaker only.
        ///     The server is signalling quota exhaustion or infra-level unavailability;
        ///     all paths on this origin are equally affected.
        ///   </item>
        ///   <item>
        ///     <b>500</b> → <paramref name="endpoint"/> breaker only.
        ///     A handler crash is path-specific and should not penalise sibling paths.
        ///   </item>
        /// </list>
        /// </summary>
        private static void RecordCircuitBreakerFailure(
            HostState host, EndpointState endpoint, HttpStatusCode code)
        {
            switch (code)
            {
                case HttpStatusCode.TooManyRequests:      // 429
                case HttpStatusCode.BadGateway:           // 502
                case HttpStatusCode.ServiceUnavailable:   // 503
                case HttpStatusCode.GatewayTimeout:       // 504
                    host.CircuitBreaker.RecordFailure();
                    break;

                case HttpStatusCode.InternalServerError:  // 500
                    endpoint.CircuitBreaker.RecordFailure();
                    break;

                // Any other retryable code added in future: default to host breaker
                // because we can't know whether it is path-specific.
                default:
                    host.CircuitBreaker.RecordFailure();
                    break;
            }
        }

        // ── delay calculation ─────────────────────────────────────────────────

        /// <summary>
        /// Returns <see langword="true"/> for status codes that represent transient
        /// server-side conditions worth retrying.
        /// </summary>
        private static bool ShouldRetryResponse(HttpResponseMessage r) =>
            r.StatusCode == HttpStatusCode.TooManyRequests        // 429
            || r.StatusCode == HttpStatusCode.InternalServerError // 500
            || r.StatusCode == HttpStatusCode.BadGateway          // 502
            || r.StatusCode == HttpStatusCode.ServiceUnavailable  // 503
            || r.StatusCode == HttpStatusCode.GatewayTimeout      // 504
            || (int)r.StatusCode == 550;                         // 550

        /// <summary>
        /// Computes the delay before the next attempt using the three-tier priority:
        /// (1) <c>Retry-After</c> header → (2) per-endpoint learned delay →
        /// (3) exponential backoff. Decorrelated jitter is always applied to cases 2 and 3.
        /// The result is clamped to [BaseDelayMs, MaxDelayMs].
        /// </summary>
        private TimeSpan CalculateDelay(
            AdaptiveLearner learner, int attempt,
            TimeSpan? retryAfter, HttpStatusCode? code)
        {
            // Tier 1: the server told us exactly how long to wait — honour it.
            if (retryAfter.HasValue && retryAfter.Value > TimeSpan.Zero)
                return Clamp(retryAfter.Value + AddJitter(retryAfter.Value * 0.1));

            // Tier 2/3: blend learned suggestion with exponential backoff floor.
            var learned = learner.GetSuggestedDelay(attempt, code);
            var exponential = TimeSpan.FromMilliseconds(
                _options.BaseDelayMs * Math.Pow(_options.BackoffMultiplier, attempt));

            var baseDelay = learned.HasValue
                ? TimeSpan.FromMilliseconds(Math.Max(
                    learned.Value.TotalMilliseconds,
                    exponential.TotalMilliseconds * 0.5))   // floor at 50% of exponential
                : exponential;

            return Clamp(AddDecorrelatedJitter(baseDelay));
        }

        /// <summary>
        /// Thread-local <see cref="Random"/> instances.
        /// <para>
        /// <c>Random.Shared</c> is not available in .NET Standard 2.1 (introduced in
        /// .NET 6). A <see cref="ThreadLocal{T}"/> gives each thread its own
        /// <see cref="Random"/> seeded from <see cref="Guid.NewGuid"/> so that
        /// concurrent callers produce independent jitter without lock contention.
        /// </para>
        /// </summary>
        private static readonly ThreadLocal<Random> _rng =
            new ThreadLocal<Random>(() => new Random(Guid.NewGuid().GetHashCode()));

        /// <summary>
        /// Adds uniform random jitter in [0, <paramref name="d"/>].
        /// Used only for the <c>Retry-After</c> path.
        /// </summary>
        private static TimeSpan AddJitter(TimeSpan d) =>
            TimeSpan.FromMilliseconds(_rng.Value!.NextDouble() * d.TotalMilliseconds);

        /// <summary>
        /// Applies decorrelated jitter: <c>rand(BaseDelayMs, min(MaxDelayMs, base×3))</c>.
        /// Produces an uncorrelated spread that prevents multiple concurrent clients
        /// from synchronising their retries (thundering-herd problem).
        /// </summary>
        private TimeSpan AddDecorrelatedJitter(TimeSpan baseDelay)
        {
            var min = _options.BaseDelayMs;
            var cap = _options.MaxDelayMs;
            var prev = baseDelay.TotalMilliseconds;
            var ms = _rng.Value!.NextDouble() * (Math.Min(cap, prev * 3) - min) + min;
            return TimeSpan.FromMilliseconds(ms);
        }

        /// <summary>Clamps <paramref name="d"/> to [BaseDelayMs, MaxDelayMs].</summary>
        private TimeSpan Clamp(TimeSpan d)
        {
            var lo = TimeSpan.FromMilliseconds(_options.BaseDelayMs);
            var hi = TimeSpan.FromMilliseconds(_options.MaxDelayMs);
            return d < lo ? lo : d > hi ? hi : d;
        }

        /// <summary>
        /// Parses the <c>Retry-After</c> header. Supports delta-seconds and HTTP-date formats.
        /// Returns <see langword="null"/> when the header is absent.
        /// </summary>
        private static TimeSpan? ExtractRetryAfter(HttpResponseMessage r)
        {
            if (r.Headers.RetryAfter?.Delta is { } delta) return delta;
            if (r.Headers.RetryAfter?.Date is { } date)
            {
                var w = date - DateTimeOffset.UtcNow;
                return w > TimeSpan.Zero ? w : TimeSpan.Zero;
            }
            return null;
        }

        // ── persistence wiring ────────────────────────────────────────────────

        /// <summary>
        /// Collects the state of every known endpoint into a single
        /// <see cref="RetryPolicyState"/> for serialisation.
        /// </summary>
        private RetryPolicyState ExportState() => new RetryPolicyState()
        {
            PerEndpointState = _endpointStates.ToDictionary(
                kv => kv.Key.Value,
                kv => new PerEndpointPolicyState
                {
                    Statistics = kv.Value.Stats.ExportState(),
                    Learner = kv.Value.Learner.ExportState(),
                    CircuitBreaker = kv.Value.CircuitBreaker.ExportState()
                }),
            PerHostState = _hostStates.ToDictionary(
                kv => kv.Key.Value,
                kv => new PerHostPolicyState
                {
                    CircuitBreaker = kv.Value.CircuitBreaker.ExportState()
                })
        };

        private void ImportState(RetryPolicyState s)
        {
            foreach (var (keyValue, epState) in s.PerEndpointState)
            {
                var endpoint = _endpointStates.GetOrAdd(
                    EndpointKeyFromString(keyValue), _ => new EndpointState(_options));
                endpoint.Stats.ImportState(epState.Statistics);
                endpoint.Learner.ImportState(epState.Learner);
                endpoint.CircuitBreaker.ImportState(epState.CircuitBreaker);
            }

            foreach (var (keyValue, hostState) in s.PerHostState)
            {
                var host = _hostStates.GetOrAdd(
                    HostKeyFromString(keyValue), _ => new HostState(_options));
                host.CircuitBreaker.ImportState(hostState.CircuitBreaker);
            }
        }

        /// <summary>
        /// Reconstructs an <see cref="EndpointKey"/> from its persisted string value.
        /// Used during state restore when the struct's static <c>From(Uri)</c> factory
        /// is not applicable (we already have the normalised string).
        /// </summary>
        private static EndpointKey EndpointKeyFromString(string value) =>
            Uri.TryCreate(value, UriKind.Absolute, out var uri)
                ? EndpointKey.From(uri)
                : throw new InvalidOperationException($"Cannot restore EndpointKey from '{value}'.");

        private static HostKey HostKeyFromString(string value) =>
            Uri.TryCreate(value, UriKind.Absolute, out var uri)
                ? HostKey.From(uri)
                : throw new InvalidOperationException($"Cannot restore HostKey from '{value}'.");

        /// <summary>Forces an immediate save of all per-endpoint state.</summary>
        public Task FlushAsync(CancellationToken ct = default)
            => _persistence?.FlushAsync(ct) ?? Task.CompletedTask;

        /// <summary>
        /// Stops the background save timer, performs a final flush, and disposes the
        /// internal <see cref="System.Net.Http.HttpClient"/>.
        /// </summary>
        public async ValueTask DisposeAsync()
        {
            if (null != _persistence)
                await _persistence.DisposeAsync();

            _httpClient.Dispose();
        }

        // ── public diagnostics ────────────────────────────────────────────────

        /// <summary>
        /// Returns a statistics snapshot for the given endpoint URI, or
        /// <see langword="null"/> if no requests have been made to it yet.
        /// </summary>
        public RetrySnapshot GetStatisticsSnapshot(Uri uri) =>
            _endpointStates.TryGetValue(EndpointKey.From(uri), out var ep)
                ? ep.Stats.GetSnapshot()
                : null;

        /// <summary>
        /// Returns a learner diagnostic snapshot for the given endpoint URI, or
        /// <see langword="null"/> if no requests have been made to it yet.
        /// </summary>
        public LearnerSnapshot GetLearnerSnapshot(Uri uri) =>
            _endpointStates.TryGetValue(EndpointKey.From(uri), out var ep)
                ? ep.Learner.GetSnapshot()
                : null;

        /// <summary>
        /// Returns the path-level (500) circuit state for the given URI, or
        /// <see langword="null"/> if the endpoint has not been seen yet.
        /// </summary>
        public CircuitBreakerStateEnum? GetEndpointCircuitState(Uri uri) =>
            _endpointStates.TryGetValue(EndpointKey.From(uri), out var ep)
                ? (CircuitBreakerStateEnum?)ep.CircuitBreaker.State
                : null;

        /// <summary>
        /// Returns the host-level (429 / gateway / transport) circuit state for the
        /// given URI, or <see langword="null"/> if the host has not been seen yet.
        /// </summary>
        public CircuitBreakerStateEnum? GetHostCircuitState(Uri uri) =>
            _hostStates.TryGetValue(HostKey.From(uri), out var h)
                ? (CircuitBreakerStateEnum?)h.CircuitBreaker.State
                : null;

        /// <summary>
        /// Returns a combined diagnostic snapshot for every known endpoint and host.
        /// Useful for health-check endpoints that need a global overview.
        /// </summary>
        public PolicyDiagnostics GetAllDiagnostics() => new PolicyDiagnostics()
        {
            Endpoints = _endpointStates.ToDictionary(
                kv => kv.Key.Value,
                kv => new EndpointDiagnostics
                {
                    Statistics = kv.Value.Stats.GetSnapshot(),
                    LearnerData = kv.Value.Learner.GetSnapshot(),
                    CircuitState = kv.Value.CircuitBreaker.State
                }),
            Hosts = _hostStates.ToDictionary(
                kv => kv.Key.Value,
                kv => new HostDiagnostics
                {
                    CircuitState = kv.Value.CircuitBreaker.State
                })
        };

        /// <summary>Total successful persistence saves in this session.</summary>
        public long PersistenceSaveCount => _persistence?.SaveCount ?? 0;

        /// <summary>UTC timestamp of the most recent successful persistence save.</summary>
        public DateTimeOffset? LastSavedAt => _persistence?.LastSavedAt;
    }
}
