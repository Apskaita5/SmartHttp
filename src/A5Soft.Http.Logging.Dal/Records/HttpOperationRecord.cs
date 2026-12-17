using System;

namespace A5Soft.Http.Logging.Dal.Records
{
    /// <summary>
    /// One call to the HTTP service, with all its attempts: a row of the <c>http_operations</c> table.
    /// </summary>
    /// <remarks>
    /// <para><b>What a row is.</b> One call such as SendAsync, DownloadAsync or ForwardFileAsync, from the
    /// moment it was made until it returned or threw. It covers every attempt (retries) and all the waiting
    /// between them. This is the view of the caller, the code that made the call. <c>http_attempts</c> is
    /// the view of the server.</para>
    /// <para><b>Grain and joins.</b> One row per call. <see cref="OperationId"/> is unique and joins to
    /// <c>http_attempts.operation_id</c>. The row is written when the call ends, into the month file of the
    /// call's start (UTC), together with all its attempts.</para>
    /// <para><b>Units and formats.</b> As in <see cref="HttpAttemptRecord"/>:
    /// <list type="bullet">
    /// <item>Times are UTC without a time zone marker.</item>
    /// <item>Durations are milliseconds.</item>
    /// <item>Booleans are 0/1.</item>
    /// <item>Enumerations are stored as their names.</item>
    /// </list></para>
    /// <para><b>Columns taken from the last attempt.</b> <see cref="Host"/>, <see cref="Endpoint"/>,
    /// <see cref="FinalOutcome"/> and <see cref="FinalStatus"/> are copied from the last attempt, so most
    /// questions about calls need no join.</para>
    /// <para><b>Typical uses.</b>
    /// <list type="bullet">
    /// <item>What callers experience: success rate (<c>AVG(succeeded)</c>) and the distribution of
    /// <see cref="DurationMs"/>, grouped by host and endpoint.</item>
    /// <item>How much retries help: calls with Attempts &gt; 1 that succeeded.</item>
    /// <item>Where the time goes: <see cref="DurationMs"/> against <see cref="RetryDelayMs"/> and
    /// <see cref="ThrottleWaitMs"/>.</item>
    /// </list></para>
    /// </remarks>
    public class HttpOperationRecord
    {
        /// <summary>
        /// Column <c>id</c>: the row id (autoincrement), assigned on insert.
        /// </summary>
        /// <remarks>Unique within one month file only; ids start again in every month file. Use
        /// <see cref="OperationId"/> to identify a call across files.</remarks>
        public long? Id { get; set; }

        /// <summary>
        /// Column <c>operation_id</c>: the unique id of the call, shared by all its attempts.
        /// </summary>
        /// <remarks>Joins to <c>http_attempts.operation_id</c>. Unique index. Stored as 32 hex digits
        /// without dashes.</remarks>
        public Guid OperationId { get; set; }

        /// <summary>
        /// Column <c>kind</c>: which service method made the call. One of:
        /// <list type="bullet">
        /// <item>Send: SendAsync, with the response read as text.</item>
        /// <item>SendCustom: SendAsync&lt;T&gt;, with the response read by the caller's own code.</item>
        /// <item>Download: DownloadAsync or DownloadToFileAsync, with the response copied to a stream or
        /// file.</item>
        /// <item>Forward: ForwardFileAsync, a download streamed straight into an upload.</item>
        /// </list>
        /// </summary>
        /// <remarks>Analyse durations per kind. Downloads and forwards take as long as the transfer, so
        /// mixing them with API calls distorts latency statistics.</remarks>
        public string Kind { get; set; }

        /// <summary>
        /// Column <c>started_utc</c>: when the call was made (UTC).
        /// </summary>
        /// <remarks>The time column for time series of calls. Indexed. It also decides the month file of
        /// the call and all its attempts.</remarks>
        public DateTime StartedUtc { get; set; }

        /// <summary>
        /// Column <c>duration_ms</c>: milliseconds from the call to its end. This is the total time the
        /// caller waited.
        /// </summary>
        /// <remarks>
        /// <para>It includes every attempt, the retry delays between them and all throttle waits. It is
        /// roughly the sum of the attempts' durations, the retry delays and the throttle waits. Count each
        /// retry delay once; see the note on <see cref="ThrottleWaitMs"/>. Use it for caller-side latency
        /// and timeouts. Use <c>http_attempts.duration_ms</c> for server-side
        /// latency.</para>
        /// <para>Always set in stored rows, because the row is written only after the call ends. The type is
        /// nullable only because the library's value is unset while a call runs.</para>
        /// </remarks>
        public double? DurationMs { get; set; }

        /// <summary>
        /// Column <c>succeeded</c>: 1 if the call returned a result, 0 if it threw: a failure after all
        /// retries, a cancellation, or an error in the caller's own code.
        /// </summary>
        /// <remarks>
        /// <para>The caller-side success rate is <c>AVG(succeeded)</c>. It is usually higher than the
        /// attempt-level success rate, and the difference is what retries recovered.</para>
        /// <para>Normally Succeeded = 1 exactly when <see cref="FinalOutcome"/> = 'Success'. A mismatch
        /// means the call ended for a reason outside the HTTP attempt, e.g. an exception from the caller's
        /// own request factory or response reader. Always set in stored rows (see
        /// <see cref="DurationMs"/>).</para>
        /// </remarks>
        public bool? Succeeded { get; set; }

        /// <summary>
        /// Column <c>attempts</c>: the number of attempt records the call produced. This is the number of
        /// its rows in <c>http_attempts</c>, rows rejected by the throttle included.
        /// </summary>
        /// <remarks>
        /// <para>For Send, SendCustom and Download calls, this is the number of tries: 1 means no retry.
        /// For Forward calls, each try has a download row and, if the download got that far, an upload row.
        /// A forward that succeeded at the first try therefore has 2. To count tries for any kind, use
        /// <c>MAX(http_attempts.attempt) + 1</c>.</para>
        /// <para>0 means the call failed before its first attempt started, for example because the
        /// caller's request factory threw.</para>
        /// </remarks>
        public int Attempts { get; set; }

        /// <summary>
        /// Column <c>retry_delay_ms</c>: the total retry delay of the call, in milliseconds. This is the sum
        /// of <c>http_attempts.next_delay_ms</c> over its attempts. 0 if there was no retry.
        /// </summary>
        /// <remarks>Time the caller spent waiting before retries, as decided by the retry policy and the
        /// server's Retry-After. If the call was cancelled during a delay, the whole delay is still counted.
        /// A large share of <see cref="DurationMs"/> here means failures, not slow servers, made the call
        /// slow.</remarks>
        public double RetryDelayMs { get; set; }

        /// <summary>
        /// Column <c>throttle_wait_ms</c>: the total throttle queue wait of the call's attempts, in
        /// milliseconds. This is the sum of <c>http_attempts.throttle_wait_ms</c>. 0 if every attempt was
        /// admitted at once.
        /// </summary>
        /// <remarks>
        /// <para>Time the caller lost to client-side limits (rules, and pauses after 429s or rate-limit
        /// headers).</para>
        /// <para>Note: in A5Soft.Http builds where the wait is counted from the moment of queueing, a
        /// retry's wait includes its retry delay. Then <see cref="RetryDelayMs"/> is counted again here,
        /// and the throttle wait alone is <c>throttle_wait_ms - retry_delay_ms</c>.</para>
        /// </remarks>
        public double ThrottleWaitMs { get; set; }

        /// <summary>
        /// Column <c>host</c>: the server of the last attempt, as a lower-case 'scheme://host[:port]'
        /// (see <see cref="HttpAttemptRecord.Host"/>).
        /// </summary>
        /// <remarks>For a Forward call it is the host of the last attempt's last leg: usually the upload
        /// target, or the download source if the last download failed. An empty string if the call
        /// produced no attempt.</remarks>
        public string Host { get; set; }

        /// <summary>
        /// Column <c>endpoint</c>: the path template of the last attempt, with ids replaced by '{id}', e.g.
        /// '/orders/{id}' (see <see cref="HttpAttemptRecord.Endpoint"/>).
        /// </summary>
        /// <remarks>Group by host and endpoint for caller-side statistics per endpoint. For Forward calls,
        /// the same leg rule as for <see cref="Host"/> applies. An empty string if the call produced no
        /// attempt.</remarks>
        public string Endpoint { get; set; }

        /// <summary>
        /// Column <c>final_outcome</c>: the outcome of the last attempt: Success, StatusCode, Timeout,
        /// Network, Tls, Throttled, ContentType, Target, Interrupted or Cancelled (see
        /// <see cref="HttpAttemptRecord.Outcome"/>). 'None' if the call produced no attempt with an
        /// outcome.
        /// </summary>
        /// <remarks>For a failed call, this is why it failed in the end. Group failed calls
        /// (Succeeded = 0) by it to see the main causes. Interrupted means the upload of a forward was
        /// broken off because its download failed. Join to the attempts and look at the Download row for
        /// the real cause.</remarks>
        public string FinalOutcome { get; set; }

        /// <summary>
        /// Column <c>final_status</c>: the HTTP status code of the last attempt's response, as the server
        /// sent it (not translated).
        /// </summary>
        /// <remarks>Null if the last attempt got no response: timeout before headers, network or TLS
        /// failure, throttled, cancelled, or no attempt.</remarks>
        public int? FinalStatus { get; set; }
    }
}
