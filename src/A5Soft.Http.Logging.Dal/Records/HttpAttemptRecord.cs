using System;

namespace A5Soft.Http.Logging.Dal.Records
{
    /// <summary>
    /// One request attempt: a row of the <c>http_attempts</c> table.
    /// </summary>
    /// <remarks>
    /// <para><b>What a row is.</b> One try of an operation: the first try, or a retry. A file forwarding
    /// attempt (operation kind Forward) gives two rows with the same <see cref="Attempt"/>, one with
    /// <see cref="Leg"/> = Download and one with Upload. An attempt the throttle rejected is also a row, with
    /// <see cref="Outcome"/> = Throttled and nothing sent.</para>
    /// <para><b>Grain and joins.</b> <see cref="OperationId"/> links the rows of one call and joins to
    /// <c>http_operations.operation_id</c>. All rows of an operation are stored in the month file of the
    /// operation's start (UTC), even if a retry ran into the next month.</para>
    /// <para><b>Units and formats.</b>
    /// <list type="bullet">
    /// <item>Times are UTC without a time zone marker. In SQLite they are ISO 8601 text, which sorts and
    /// compares correctly as a string.</item>
    /// <item>Durations are milliseconds, as fractional numbers.</item>
    /// <item>Booleans are 0/1.</item>
    /// <item>Enumerations are stored as their names, e.g. 'Timeout'.</item>
    /// <item>Text is cut to the column length.</item>
    /// </list></para>
    /// <para><b>Timeline of an attempt.</b>
    /// <see cref="StartedUtc"/> (the attempt is created)
    /// → throttle queue (<see cref="ThrottleWaitMs"/>)
    /// → <see cref="SentUtc"/>
    /// → response headers (<see cref="TimeToHeadersMs"/>)
    /// → body read or transferred (<see cref="DurationMs"/>).
    /// If there is a retry, it follows after <see cref="NextDelayMs"/>.</para>
    /// <para><b>Typical uses.</b>
    /// <list type="bullet">
    /// <item>Latency: average and percentiles of <see cref="DurationMs"/> or <see cref="TimeToHeadersMs"/>,
    /// grouped by <see cref="Host"/> and <see cref="Endpoint"/>, filtered to Outcome = 'Success'.</item>
    /// <item>Error rates: <see cref="Outcome"/> grouped by host and endpoint.</item>
    /// <item>Server health: BlamesServer = 1.</item>
    /// <item>Rate limiting: Status = 429, <see cref="RetryAfterMs"/>, and the RateLimit* columns.</item>
    /// <item>Throttling cost: <see cref="ThrottleWaitMs"/> and Outcome = 'Throttled'.</item>
    /// </list></para>
    /// </remarks>
    public class HttpAttemptRecord
    {
        #region Identity

        /// <summary>
        /// Column <c>id</c>: the row id (autoincrement), assigned on insert.
        /// </summary>
        /// <remarks>Unique within one month file only; ids start again in every month file. Use
        /// <see cref="OperationId"/> with <see cref="Attempt"/> and <see cref="Leg"/> to identify an
        /// attempt across files. Ids follow the insert order, which is close to, but not exactly, the order
        /// of <see cref="StartedUtc"/>.</remarks>
        public long? Id { get; set; }

        /// <summary>
        /// Column <c>operation_id</c>: the id of the operation (one call to the HTTP service) the attempt
        /// belongs to. All attempts of a call share it.
        /// </summary>
        /// <remarks>Joins to <c>http_operations.operation_id</c>, where it is unique. Stored as 32 hex
        /// digits without dashes. Indexed.</remarks>
        public Guid OperationId { get; set; }

        /// <summary>
        /// Column <c>attempt</c>: the attempt number within the operation: 0 is the first try, 1 the first
        /// retry, and so on.
        /// </summary>
        /// <remarks>
        /// <list type="bullet">
        /// <item>Attempt &gt; 0 marks a retry. The number of retries a call needed is
        /// <c>MAX(attempt)</c> per operation.</item>
        /// <item>Both legs of a forwarding attempt have the same number.</item>
        /// <item>The library retries only transient failures, so a row with Attempt &gt; 0 means the
        /// previous attempt failed with IsTransient = 1.</item>
        /// </list>
        /// </remarks>
        public int Attempt { get; set; }

        /// <summary>
        /// Column <c>leg</c>: which request of the attempt this row describes. One of:
        /// <list type="bullet">
        /// <item>Single: the only request of a Send, SendCustom or Download operation.</item>
        /// <item>Download: the source request of a file forwarding attempt.</item>
        /// <item>Upload: the target request of a file forwarding attempt.</item>
        /// </list>
        /// </summary>
        /// <remarks>When analysing the servers, filter or group by leg. The two legs of a forward usually
        /// go to different hosts. An Upload row with Outcome = 'Interrupted' failed because of its
        /// download, not because of the upload server.</remarks>
        public string Leg { get; set; }

        #endregion

        #region Request

        /// <summary>
        /// Column <c>method</c>: the HTTP method, e.g. 'GET', 'POST'.
        /// </summary>
        public string Method { get; set; }

        /// <summary>
        /// Column <c>priority</c>: the request's priority in the throttle queue. One of:
        /// <list type="bullet">
        /// <item>Interactive: a user is waiting.</item>
        /// <item>Normal: the default.</item>
        /// <item>Background: batch work.</item>
        /// </list>
        /// </summary>
        /// <remarks>Compare <see cref="ThrottleWaitMs"/> by priority to see whether interactive requests
        /// really get ahead of background ones under load.</remarks>
        public string Priority { get; set; }

        /// <summary>
        /// Column <c>host</c>: the server, as a lower-case 'scheme://host[:port]', e.g.
        /// 'https://api.example.com'. The port is included only if it is not the scheme's default.
        /// </summary>
        /// <remarks>The main grouping column for per-server statistics. Indexed. The scheme is part of the
        /// value, so http:// and https:// on the same host are separate groups.</remarks>
        public string Host { get; set; }

        /// <summary>
        /// Column <c>endpoint</c>: the path with its id segments replaced by '{id}', e.g.
        /// '/orders/{id}/lines'.
        /// </summary>
        /// <remarks>
        /// <para>A segment is treated as an id if it is all digits, a GUID, or a hex string of 16
        /// characters or more. A trailing '/' is removed, and an empty path is '/'.</para>
        /// <para>Group by host and endpoint for per-endpoint statistics: '/orders/1047' and '/orders/1048'
        /// are the same endpoint. Ids in other forms (slugs, short codes) are not replaced and show up as
        /// separate endpoints.</para>
        /// </remarks>
        public string Endpoint { get; set; }

        /// <summary>
        /// Column <c>path</c>: the actual path as sent (URL-escaped), without the query string, e.g.
        /// '/orders/1047'.
        /// </summary>
        /// <remarks>Use it to find the requests for a specific resource. The query string is not a column.
        /// For attempts with details, it is in <see cref="DetailsJson"/> (property "query"), with secret
        /// parameters redacted.</remarks>
        public string Path { get; set; }

        #endregion

        #region Timing

        /// <summary>
        /// Column <c>started_utc</c>: when the attempt was created (UTC), before it waited in the throttle
        /// queue.
        /// </summary>
        /// <remarks>
        /// <para>The time column for time series (requests per hour, per day). Indexed. A retry's attempt is
        /// created when the previous attempt fails, so its StartedUtc is also before its retry delay.</para>
        /// <para>This is not when the request was sent: use <see cref="SentUtc"/> for that.</para>
        /// </remarks>
        public DateTime StartedUtc { get; set; }

        /// <summary>
        /// Column <c>sent_utc</c>: when the request was sent (UTC), after it was admitted by the throttle.
        /// </summary>
        /// <remarks>Null if nothing was sent: the throttle rejected the request (Outcome = 'Throttled'), or
        /// the call was cancelled while waiting in the queue.</remarks>
        public DateTime? SentUtc { get; set; }

        /// <summary>
        /// Column <c>time_to_headers_ms</c>: milliseconds from sending the request to receiving the
        /// response headers.
        /// </summary>
        /// <remarks>
        /// <para>The server's response time: connection setup (when a new connection is needed), the
        /// upload of the request body, and the server's processing until it starts answering. It is the
        /// best column for comparing how fast servers or endpoints answer.</para>
        /// <para>Null if no response arrived: timeout before headers, network or TLS failure, not
        /// sent.</para>
        /// </remarks>
        public double? TimeToHeadersMs { get; set; }

        /// <summary>
        /// Column <c>duration_ms</c>: milliseconds from sending the request to the end of the attempt,
        /// including reading or transferring the response body. The throttle wait is not included.
        /// </summary>
        /// <remarks>
        /// <para><c>duration_ms - time_to_headers_ms</c> is the body transfer time. For downloads and
        /// forwards that is most of the time, and it depends on the size: relate it to
        /// <see cref="ContentLength"/>.</para>
        /// <para>On a failure, this is how long it took to fail. For a timeout that is close to the
        /// configured timeout. Null if the request was not sent.</para>
        /// </remarks>
        public double? DurationMs { get; set; }

        #endregion

        #region Throttle

        /// <summary>
        /// Column <c>throttle_key</c>: the throttle budget the request was counted against. This is the base
        /// URL, or the base URL and the path template when an endpoint rule applies (e.g.
        /// 'https://api.example.com /orders/search').
        /// </summary>
        /// <remarks>Requests with the same key share one budget (rate, concurrency, pause). Null if the
        /// attempt never reached throttle admission, for example because it was cancelled while
        /// waiting.</remarks>
        public string ThrottleKey { get; set; }

        /// <summary>
        /// Column <c>throttle_rule</c>: the id of the throttle rule that was applied.
        /// </summary>
        /// <remarks>The library's built-in rule is used when no configured rule matches. It has no limits,
        /// but it still pauses a host after a 429. Group by this column to check whether a rule is actually
        /// applied to the hosts it was meant for. Null in the same cases as
        /// <see cref="ThrottleKey"/>.</remarks>
        public string ThrottleRule { get; set; }

        /// <summary>
        /// Column <c>throttle_wait_ms</c>: milliseconds the request waited in the throttle queue before it
        /// was admitted, or before it was rejected. 0 if it was admitted at once.
        /// </summary>
        /// <remarks>
        /// <para>This shows what the client-side limits cost you. Waits that are often high for a key
        /// mean its rule (or the server's 429s and rate-limit headers) is holding traffic back.</para>
        /// <para>Note: in A5Soft.Http builds where the wait is counted from the moment of queueing, a
        /// retry's wait also includes its retry delay (the previous attempt's <see cref="NextDelayMs"/>).
        /// Subtract that delay to get the time spent in the throttle alone.</para>
        /// </remarks>
        public double ThrottleWaitMs { get; set; }

        /// <summary>
        /// Column <c>throttle_in_flight</c>: the number of requests of this throttle key that were in
        /// flight when this request was admitted or rejected. An admitted request counts itself.
        /// </summary>
        /// <remarks>How busy the key was at that moment. Compare it with the rule's maximum concurrency to
        /// see whether concurrency is what limits the throughput. Null in the same cases as
        /// <see cref="ThrottleKey"/>.</remarks>
        public int? ThrottleInFlight { get; set; }

        /// <summary>
        /// Column <c>throttle_queue_length</c>: the number of requests of this throttle key waiting in
        /// the queue when this request was admitted or rejected.
        /// </summary>
        /// <remarks>An approximate measure of backlog. When the request was admitted from the queue, the
        /// value may count the request itself, and others admitted at the same moment. A queue that grows
        /// over time means the key gets more requests than its limits let through. Null in the same cases
        /// as <see cref="ThrottleKey"/>.</remarks>
        public int? ThrottleQueueLength { get; set; }

        /// <summary>
        /// Column <c>throttle_rate</c>: the request rate (per second) the throttle enforced for the key at
        /// that moment. This is the rule's rate, or a lower temporary rate taken from the server's
        /// rate-limit headers.
        /// </summary>
        /// <remarks>Null if the key has no rate limit at that moment. A value below the rule's rate means
        /// the server asked the client to slow down.</remarks>
        public double? ThrottleRate { get; set; }

        /// <summary>
        /// Column <c>throttle_paused_until_utc</c>: until when the key was paused (UTC), at that moment.
        /// Pauses come from a 429, a 503 with Retry-After, or rate-limit headers saying the budget is used
        /// up.
        /// </summary>
        /// <remarks>Null if the key was not paused. A pause that is still running at admission or
        /// rejection means this request was held back by the server's earlier "slow down". To see how often
        /// and how long servers make you wait, look at this column for rows with a 429 status.</remarks>
        public DateTime? ThrottlePausedUntilUtc { get; set; }

        /// <summary>
        /// Column <c>throttle_reject_reason</c>: why the throttle rejected the request. It starts with the
        /// limit that held it back ("pause", "rate", "spacing" or "concurrency"), followed by an
        /// explanation.
        /// </summary>
        /// <remarks>Set only for Outcome = 'Throttled', null otherwise. Group rejections by the first word
        /// to see which limit causes them.</remarks>
        public string ThrottleRejectReason { get; set; }

        /// <summary>
        /// Column <c>throttle_lower_bound_ms</c>: for a rejected request, the earliest it could have been
        /// admitted, in milliseconds from the rejection. The throttle is certain of this value: it comes
        /// from the pause, the rate and the spacing.
        /// </summary>
        /// <remarks>Set only for Outcome = 'Throttled'. Compare it with the request's maximum throttle wait
        /// to see by how much a request missed its deadline.</remarks>
        public double? ThrottleLowerBoundMs { get; set; }

        /// <summary>
        /// Column <c>throttle_expected_ms</c>: for a rejected request, the expected wait in milliseconds
        /// from the rejection. It adds the likely wait for a free concurrency slot, based on the average
        /// duration of recent requests.
        /// </summary>
        /// <remarks>Set only when the request used the WhenLikely rejection mode and was rejected; null
        /// otherwise. It is an estimate, so it can be wrong in either direction.</remarks>
        public double? ThrottleExpectedMs { get; set; }

        #endregion

        #region Response

        /// <summary>
        /// Column <c>status</c>: the HTTP status code the server returned, e.g. 200, 404, 429, 503.
        /// </summary>
        /// <remarks>
        /// <para>Null if no response arrived: timeout before headers, network or TLS failure, throttled,
        /// cancelled before the headers.</para>
        /// <para>A failure at the HTTP level is Outcome = 'StatusCode' with this column set. A failure
        /// below HTTP has this column null.</para>
        /// </remarks>
        public int? Status { get; set; }

        /// <summary>
        /// Column <c>translated_status</c>: the status code after the request options' status
        /// translation. Equal to <see cref="Status"/> when no translation applied.
        /// </summary>
        /// <remarks>The library decides success, failure, retries and throttling from this value. A
        /// translation is typically a server's own "too many requests" code mapped to 429. Rows where it
        /// differs from Status show which translations actually happen. Null when Status is null.</remarks>
        public int? TranslatedStatus { get; set; }

        /// <summary>
        /// Column <c>http_version</c>: the HTTP version of the response, e.g. '1.1' or '2.0'.
        /// </summary>
        /// <remarks>Null if no response arrived.</remarks>
        public string HttpVersion { get; set; }

        /// <summary>
        /// Column <c>content_type</c>: the MIME type of the response body, without its parameters, e.g.
        /// 'application/json' or 'text/html'.
        /// </summary>
        /// <remarks>Null if no response arrived, or if the response had no Content-Type. Unexpected values
        /// (an HTML error page instead of JSON) often point to a proxy, a login page or a maintenance
        /// page.</remarks>
        public string ContentType { get; set; }

        /// <summary>
        /// Column <c>content_length</c>: the length of the response body in bytes, as the server declared
        /// it.
        /// </summary>
        /// <remarks>Null if unknown: chunked responses, or a body that was compressed and then decompressed.
        /// It is the declared size, not a count of the bytes received. Use it with <see cref="DurationMs"/>
        /// to estimate transfer speed.</remarks>
        public long? ContentLength { get; set; }

        #endregion

        #region Server throttling signals

        /// <summary>
        /// Column <c>retry_after_ms</c>: how long the server asked the client to wait, in milliseconds
        /// counted from when the response arrived. Comes from the Retry-After header, either a number of
        /// seconds or a date.
        /// </summary>
        /// <remarks>Usually set with a 429 or 503 status; null if the header was not present. Servers that
        /// send it often are telling you the client sends too fast for them.</remarks>
        public double? RetryAfterMs { get; set; }

        /// <summary>
        /// Column <c>ratelimit_limit</c>: the server's request budget for its current window, from the
        /// RateLimit-Limit, X-RateLimit-Limit or X-Rate-Limit-Limit header.
        /// </summary>
        /// <remarks>Null if the server did not send it. The window length depends on the server; see
        /// <see cref="RateLimitPolicy"/>.</remarks>
        public long? RateLimitLimit { get; set; }

        /// <summary>
        /// Column <c>ratelimit_remaining</c>: the requests the server said were left in its current
        /// window, from the RateLimit-Remaining, X-RateLimit-Remaining or X-Rate-Limit-Remaining header.
        /// </summary>
        /// <remarks>Null if not sent. Values near 0 show how close the client comes to the server's limit.
        /// When it is 0, the throttle pauses the key until <see cref="RateLimitResetUtc"/>.</remarks>
        public long? RateLimitRemaining { get; set; }

        /// <summary>
        /// Column <c>ratelimit_reset_utc</c>: when the server's current rate-limit window resets (UTC), from
        /// the RateLimit-Reset, X-RateLimit-Reset or X-Rate-Limit-Reset header.
        /// </summary>
        /// <remarks>Null if not sent. Every header form is converted to a point in time: seconds from the
        /// response, or a Unix time in seconds or milliseconds.</remarks>
        public DateTime? RateLimitResetUtc { get; set; }

        /// <summary>
        /// Column <c>ratelimit_policy</c>: the raw RateLimit-Policy header, e.g. '100;w=60' (100 requests
        /// per 60 seconds).
        /// </summary>
        /// <remarks>Null if not sent. It is stored as sent, to document the server's real limits. Use it to
        /// tune the throttle rule for that server.</remarks>
        public string RateLimitPolicy { get; set; }

        #endregion

        #region Result

        /// <summary>
        /// Column <c>outcome</c>: what happened to the request. One of:
        /// <list type="bullet">
        /// <item>Success: an expected status, and the response was processed.</item>
        /// <item>StatusCode: an unexpected status, after translation; see <see cref="Status"/>.</item>
        /// <item>Timeout: client timeout, attempt timeout, or no data while reading the body.</item>
        /// <item>Network: DNS, a refused or reset connection, or the connection dropped while
        /// reading.</item>
        /// <item>Tls: a TLS handshake or certificate failure.</item>
        /// <item>Throttled: the throttle could not admit the request within its maximum wait; nothing was
        /// sent.</item>
        /// <item>ContentType: the response MIME type was not allowed (file forwarding).</item>
        /// <item>Target: writing the downloaded data failed (disk full, access denied).</item>
        /// <item>Interrupted: a forwarding upload broken off because its download failed.</item>
        /// <item>Cancelled: the caller cancelled the call.</item>
        /// </list>
        /// </summary>
        /// <remarks>The main column for error statistics. Success rate =
        /// <c>SUM(outcome = 'Success') / COUNT(*)</c>. Exclude Cancelled from failure statistics, because
        /// it is the caller's decision, not a failure.</remarks>
        public string Outcome { get; set; }

        /// <summary>
        /// Column <c>is_transient</c>: 1 if the failure might go away when the request is repeated, 0 if it
        /// is permanent. Always 0 for Success.
        /// </summary>
        /// <remarks>
        /// <para><b>Transient (1):</b>
        /// <list type="bullet">
        /// <item>The transient status codes of the request options; by default 408, 429, 500, 502, 503 and
        /// 504.</item>
        /// <item>Timeouts and most network errors.</item>
        /// <item>Throttled: transient, but not retried automatically.</item>
        /// </list></para>
        /// <para><b>Permanent (0):</b> other status codes (most 4xx), TLS failures, ContentType, Target,
        /// Interrupted and Cancelled.</para>
        /// <para>Only transient failures are retried. A high transient rate on a host means it is unstable.
        /// A high permanent rate means the requests are wrong (bad input, expired credentials, moved
        /// resources).</para>
        /// </remarks>
        public bool IsTransient { get; set; }

        /// <summary>
        /// Column <c>blames_server</c>: 1 if the server (or the network to it) is responsible for the
        /// failure, i.e. Outcome is StatusCode, Timeout, Network or Tls. 0 for Success, and for failures
        /// on the client side: Throttled, ContentType, Target, Interrupted, Cancelled.
        /// </summary>
        /// <remarks>Use it to measure server reliability apart from client-side decisions:
        /// <c>AVG(blames_server)</c> per host is the share of requests that failed because of the
        /// server.</remarks>
        public bool BlamesServer { get; set; }

        /// <summary>
        /// Column <c>error_type</c>: the exception behind the failure, as up to three type names from the
        /// outermost inward, separated by '/', e.g. 'HttpRequestException/IOException/SocketException'.
        /// </summary>
        /// <remarks>Null when there was no exception: success, a status code failure, throttled. Group by
        /// it to tell network failures apart (DNS vs reset vs refused). The full exception text is in
        /// <see cref="DetailsJson"/> (property "exception").</remarks>
        public string ErrorType { get; set; }

        /// <summary>
        /// Column <c>error_detail</c>: a readable reason for the failure. This is the library's own
        /// explanation (e.g. why a MIME type or a throttled request was rejected), or else the exception
        /// message. Cut to 2000 characters.
        /// </summary>
        /// <remarks>Null for successes and for plain status code failures. For those, look at
        /// <see cref="Status"/> and the response body in <see cref="DetailsJson"/>.</remarks>
        public string ErrorDetail { get; set; }

        /// <summary>
        /// Column <c>next_delay_ms</c>: the delay before the retry that followed this attempt, in
        /// milliseconds. Null if no retry followed.
        /// </summary>
        /// <remarks>
        /// <para>Set on the failed attempt that caused the retry. With the default retry policy, the value
        /// is the exponential backoff (about 1 s, 2 s, 4 s, ... with ±20 % jitter), or the server's
        /// Retry-After when that is longer, capped at the maximum retry delay.</para>
        /// <para>Null means no retry followed, because:
        /// <list type="bullet">
        /// <item>the attempt succeeded;</item>
        /// <item>it failed permanently;</item>
        /// <item>it was the last allowed retry;</item>
        /// <item>the server's Retry-After was longer than the maximum retry delay;</item>
        /// <item>a non-idempotent request (e.g. POST) failed with an exception;</item>
        /// <item>it was throttled or cancelled, which is never retried automatically.</item>
        /// </list>
        /// A failure with null here was the operation's final result.</para>
        /// </remarks>
        public double? NextDelayMs { get; set; }

        /// <summary>
        /// Column <c>details_json</c>: the full request and response details as a JSON object, with
        /// secrets redacted.
        /// </summary>
        /// <remarks>
        /// <para><b>When it is set.</b> For every failed attempt, and for a random sample of successes
        /// (2 % by default; the logger's SuccessDetailSampleRate). Null otherwise. Because of the
        /// sampling, the presence of details says nothing about the request: compute statistics from the
        /// columns, not from this one.</para>
        /// <para><b>Properties.</b> Each is present only when there is something to write:
        /// <list type="bullet">
        /// <item>"query": the query parameters, name → value. Repeated names are joined with ", ".</item>
        /// <item>"requestHeaders", "responseHeaders": header name → value.</item>
        /// <item>"requestCookies", "responseCookies": cookie name → value.</item>
        /// <item>"deletedCookies": an array of the cookie names the response deleted.</item>
        /// <item>"requestBody", "responseBody": an object with "kind", "contentType", "length", "text", and
        /// "truncated" (true when the text was cut to the logger policy's MaxBodyChars). A multipart body
        /// also has "parts": an array of {name, fileName, contentType, length, text, truncated}.</item>
        /// <item>"exception": the exception's full text, cut to MaxExceptionChars.</item>
        /// </list></para>
        /// <para><b>Redaction.</b> The values of secret headers (Authorization, Cookie, Set-Cookie, API key
        /// headers), query parameters (token, api_key, password, ...) and form fields (password, secret,
        /// token, ...) are stored as "***", as are all cookie values by default. The names are kept.</para>
        /// <para><b>Querying.</b> In SQLite use the JSON functions, e.g.
        /// <c>json_extract(details_json, '$.responseBody.text')</c> or
        /// <c>json_extract(details_json, '$.responseHeaders."Content-Type"')</c>. Header names keep the
        /// spelling the server sent them in.</para>
        /// </remarks>
        public string DetailsJson { get; set; }

        #endregion
    }
}
