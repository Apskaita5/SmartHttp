using System;

namespace A5Soft.SmartHttp.Persistence
{
    /// <summary>
    /// Serialisable representation of a single request outcome event stored inside
    /// <see cref="StatisticsState.RecentEvents"/>.
    /// </summary>
    public class RetryEventState
    {
        /// <summary>
        /// <see langword="true"/> if the request ultimately received a non-retryable
        /// (i.e. acceptable) HTTP response; <see langword="false"/> if all retries
        /// were exhausted or a transport-level exception was thrown.
        /// </summary>
        public bool Succeeded { get; set; }

        /// <summary>
        /// Total number of HTTP attempts made before the final outcome was reached.
        /// A value of 0 means the request succeeded on the very first try with no retries.
        /// </summary>
        public int Attempts { get; set; }

        /// <summary>
        /// HTTP status code of the final response received, if any.
        /// <see langword="null"/> when the outcome was caused by a transport
        /// exception (<see cref="System.Net.Http.HttpRequestException"/>) rather
        /// than an HTTP-level error response.
        /// </summary>
        public int? StatusCode { get; set; }

        /// <summary>
        /// Approximate UTC timestamp at which this event was recorded.
        /// Because in-memory events do not carry their own timestamp, this is set
        /// to <see cref="DateTimeOffset.UtcNow"/> at serialisation time and is
        /// therefore only an approximation for very recent in-flight events.
        /// </summary>
        public DateTimeOffset OccurredAt { get; set; }
    }
}
