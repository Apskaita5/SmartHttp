using System.Net;

namespace A5Soft.SmartHttp.DTOs
{
    /// <summary>In-memory record of a single request outcome in the statistics window.</summary>
    public class RetryEvent
    {
        public RetryEvent(bool succeeded, int attempts, HttpStatusCode? statusCode)
        {
            Succeeded = succeeded;
            Attempts = attempts;
            StatusCode = statusCode;
        }

        public bool Succeeded { get; set; }

        public int Attempts { get; set; }

        public HttpStatusCode? StatusCode { get; set; }
    }
}
