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
    /// Encapsulates a single <see cref="System.Net.Http.HttpClient"/> backed by a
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
        private readonly HttpClient _httpClient;
        private static readonly Random _rnd = new Random();
        private static readonly ConcurrentDictionary<string, string> _dnsDictionary =
            new ConcurrentDictionary<string, string>();

        /// <summary>
        /// Host-level state (circuit breaker for 429 / gateway errors / transport),
        /// keyed by <c>scheme://host[:port]</c>. Shared across all paths on the same origin.
        /// </summary>
        private readonly ConcurrentDictionary<HostKey, HostState> _hostStates
            = new ConcurrentDictionary<HostKey, HostState>();

        /// <summary>
        /// Per-path state (learner, statistics, 500-only circuit breaker),
        /// keyed by <c>scheme://host[:port]/path</c>.
        /// </summary>
        private readonly ConcurrentDictionary<EndpointKey, EndpointState> _endpointStates
            = new ConcurrentDictionary<EndpointKey, EndpointState>();

        // ── policy configuration ──────────────────────────────────────────────

        /// <summary>Immutable options shared by all per-endpoint subsystem instances.</summary>
        private readonly RetryPolicyOptions _options;

        /// <summary>
        /// Optional persistence manager. <see langword="null"/> when no
        /// <see cref="IStatePersister"/> was provided (in-memory-only mode).
        /// </summary>
        private readonly PersistenceManager? _persistence;

        // ── construction ──────────────────────────────────────────────────────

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
        /// a <see cref="SocketsHttpHandler"/> configured for proper DNS reset and
        /// connection pooling.
        /// <para>
        /// <b>Why <see cref="SocketsHttpHandler"/> instead of
        /// <see cref="HttpClientHandler"/>?</b>
        /// <see cref="SocketsHttpHandler"/> is the default handler on .NET Core 2.1+
        /// and exposes <see cref="SocketsHttpHandler.PooledConnectionLifetime"/> which
        /// forces a new TCP connection (and therefore a fresh DNS lookup) after the
        /// specified interval. This is the recommended way to ensure DNS changes
        /// propagate to a long-lived singleton client without disposing and recreating it.
        /// </para>
        /// </summary>
        private static HttpClient BuildHttpClient(RetryPolicyOptions options)
        {
            var handler = new SocketsHttpHandler
            {
                // Connections are reused for up to this duration, then discarded and
                // re-established with a fresh DNS lookup. 5 minutes is a sensible
                // default that balances DNS freshness against connection overhead.
                PooledConnectionLifetime = options.PooledConnectionLifetime,

                // Keep connections idle in the pool for up to 2 minutes.
                // Prevents the pool from holding onto connections to endpoints that
                // are no longer being called frequently.
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),

                // Limit the total number of open connections per endpoint to avoid
                // exhausting ephemeral ports under burst traffic.
                MaxConnectionsPerServer = options.MaxConnectionsPerServer,

                // Automatically decompress responses to reduce payload size.
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };

            return new HttpClient(handler)
            {
                // Applies a global per-request timeout. Individual requests that do not
                // specify their own timeout via CancellationToken will be cancelled after
                // this duration. Using a CancellationTokenSource per-request is preferred
                // for fine-grained control; this is the safety net.
                Timeout = options.HttpClientTimeout
            };
        }

        // ── DNS reset ─────────────────────────────────────────────────────────

        /// <summary>
        /// Ensures that the <see cref="ServicePoint"/> for <paramref name="uri"/>
        /// has a <see cref="ServicePoint.ConnectionLeaseTimeout"/> set so that
        /// long-lived connections are periodically closed and re-established,
        /// forcing DNS re-resolution.
        /// <para>
        /// Background: the .NET <see cref="ServicePointManager"/> can cache
        /// connections indefinitely. If DNS changes (e.g. a blue/green deployment
        /// or a failover), a singleton <see cref="System.Net.Http.HttpClient"/> will
        /// keep talking to the old IP until its connections are torn down.
        /// Setting <see cref="ServicePoint.ConnectionLeaseTimeout"/> limits how long
        /// any single connection lives, ensuring the client will eventually pick up
        /// new DNS records.
        /// </para>
        /// <para>
        /// Reference:
        /// https://blogs.msdn.microsoft.com/alazarev/2017/12/29/disposable-finalizers-and-httpclient/
        /// </para>
        /// <para>
        /// This call is idempotent and O(1) after the first call per base URL
        /// because subsequent lookups are short-circuited by <see cref="_dnsDictionary"/>.
        /// On .NET 5+ with <see cref="SocketsHttpHandler"/>, DNS reset is handled
        /// by <see cref="SocketsHttpHandler.PooledConnectionLifetime"/> which is
        /// more reliable; this method provides a fallback for environments that
        /// may still use the legacy HTTP stack (HttpWebRequest / ServicePointManager).
        /// </para>
        /// </summary>
        /// <param name="uri">The request URI whose host's ServicePoint will be configured.</param>
        [DebuggerHidden]
        [DebuggerStepThrough]
        private static void EnsureDnsReset(Uri uri)
        {
            // Build the base URL key: scheme://host[:port] — no path, no query.
            var port = uri.IsDefaultPort ? string.Empty : $":{uri.Port}";
            var baseUrl = $"{uri.Scheme}://{uri.Host}{port}";

            // GetOrAdd is lock-free on the read path; the factory runs at most once
            // per unique base URL and is idempotent even if it races.
            _dnsDictionary.GetOrAdd(baseUrl, _ =>
            {
                var sp = ServicePointManager.FindServicePoint(uri);
                // 60 seconds: connections older than this are closed after the current
                // request completes, triggering a fresh TCP connection and DNS lookup.
                sp.ConnectionLeaseTimeout = 60 * 1000;
                return string.Empty;  // dummy value; ConcurrentDictionary requires non-null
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
        /// <param name="cancellationToken">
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
        public async Task<HttpResponseMessage> ExecuteAsync(
            Func<HttpRequestMessage> requestFactory,
            CancellationToken cancellationToken = default)
        {
            var firstRequest = requestFactory();
            var requestUri = firstRequest.RequestUri
                ?? throw new ArgumentException(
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

            int attempt = 0;
            HttpRequestMessage currentRequest = firstRequest;
            Exception? lastException = null;

            while (attempt <= _options.MaxRetries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    var response = await _httpClient.SendAsync(
                        currentRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

                    if (!ShouldRetryResponse(response))
                    {
                        // Success — reset both breakers and record the outcome.
                        host.CircuitBreaker.RecordSuccess();
                        endpoint.CircuitBreaker.RecordSuccess();
                        endpoint.Stats.RecordSuccess(attempt);
                        endpoint.Learner.RecordOutcome(attempt, true, null);
                        return response;
                    }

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

                    if (attempt == _options.MaxRetries) return response;

                    var delay = CalculateDelay(endpoint.Learner, attempt, retryAfter, response.StatusCode);
                    endpoint.Learner.TrackDelayUsed(attempt, delay);

                    Console.WriteLine(
                        $"[{endpointKey}] Retry {attempt + 1}/{_options.MaxRetries} " +
                        $"— Status {(int)response.StatusCode}, waiting {delay.TotalMilliseconds:F0} ms");

                    await Task.Delay(delay, cancellationToken);
                }
                catch (HttpRequestException ex)
                {
                    // Transport failure (DNS, TCP, TLS) → host breaker only.
                    // The path breaker is not involved: we never received any HTTP response.
                    lastException = ex;
                    host.CircuitBreaker.RecordFailure();
                    endpoint.Stats.RecordException(attempt);
                    endpoint.Learner.RecordOutcome(attempt, false, null);

                    if (attempt == _options.MaxRetries) throw;

                    var delay = CalculateDelay(endpoint.Learner, attempt, null, null);
                    endpoint.Learner.TrackDelayUsed(attempt, delay);

                    Console.WriteLine(
                        $"[{endpointKey}] Retry {attempt + 1}/{_options.MaxRetries} " +
                        $"— Exception: {ex.Message}, waiting {delay.TotalMilliseconds:F0} ms");

                    await Task.Delay(delay, cancellationToken);
                }

                attempt++;

                if (attempt <= _options.MaxRetries)
                    currentRequest = requestFactory();
            }

            throw new RetryExhaustedException(
                $"[{endpointKey}] All {_options.MaxRetries} retries exhausted.", lastException);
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
            || r.StatusCode == HttpStatusCode.GatewayTimeout;     // 504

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
        /// Adds uniform random jitter in [0, <paramref name="d"/>].
        /// Used only for the <c>Retry-After</c> path.
        /// </summary>
        private static TimeSpan AddJitter(TimeSpan d) =>
            TimeSpan.FromMilliseconds(_rnd.NextDouble() * d.TotalMilliseconds);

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
            var ms = _rnd.NextDouble() * (Math.Min(cap, prev * 3) - min) + min;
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
        public CircuitBreakerStateEnum? GetEndpointCircuitState(Uri uri)
        {
            if (_endpointStates.TryGetValue(EndpointKey.From(uri), out var ep))
                return ep.CircuitBreaker.State;
            return null;
        }

        /// <summary>
        /// Returns the host-level (429 / gateway / transport) circuit state for the
        /// given URI, or <see langword="null"/> if the host has not been seen yet.
        /// </summary>
        public CircuitBreakerStateEnum? GetHostCircuitState(Uri uri)
        {
            if (_hostStates.TryGetValue(HostKey.From(uri), out var h))
                return h.CircuitBreaker.State;
            return null;
        }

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
