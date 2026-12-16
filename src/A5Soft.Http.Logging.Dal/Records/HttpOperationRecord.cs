using System;

namespace A5Soft.Http.Logging.Dal.Records
{
    /// <summary>
    /// One call (with all its attempts): a row of the http_operations table.
    /// </summary>
    /// <remarks>Host, endpoint, outcome and status are those of the last attempt, so that most
    /// operation level questions need no join with http_attempts.</remarks>
    public class HttpOperationRecord
    {
        /// <summary>The row id (autoincrement), assigned on insert.</summary>
        public long? Id { get; set; }

        public Guid OperationId { get; set; }

        /// <summary>Send, SendCustom, Download or Forward.</summary>
        public string Kind { get; set; }

        public DateTime StartedUtc { get; set; }

        public double? DurationMs { get; set; }

        public bool? Succeeded { get; set; }

        public int Attempts { get; set; }

        public double RetryDelayMs { get; set; }

        public double ThrottleWaitMs { get; set; }

        public string Host { get; set; }

        public string Endpoint { get; set; }

        public string FinalOutcome { get; set; }

        public int? FinalStatus { get; set; }
    }
}
