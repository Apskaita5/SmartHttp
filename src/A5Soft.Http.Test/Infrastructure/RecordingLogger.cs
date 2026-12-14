using A5Soft.Http.Diagnostics;
using A5Soft.Http.Diagnostics.Context;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace A5Soft.Http.Tests.Infrastructure
{
    /// <summary>
    /// A logger that keeps the contexts it receives, so that tests can assert on outcomes,
    /// retry decisions, throttle data and captured details.
    /// </summary>
    public sealed class RecordingLogger : IHttpLogger
    {
        private readonly ConcurrentQueue<HttpAttemptContext> _attempts = new ConcurrentQueue<HttpAttemptContext>();
        private readonly ConcurrentQueue<HttpOperationContext> _operations = new ConcurrentQueue<HttpOperationContext>();


        public RecordingLogger(double successDetailSampleRate = 0, int maxBodyChars = HttpLogPolicy.DefaultMaxBodyChars)
        {
            Policy = new HttpLogPolicy
            {
                SuccessDetailSampleRate = successDetailSampleRate,
                MaxBodyChars = maxBodyChars
            };
        }


        public HttpLogPolicy Policy { get; }

        /// <summary>
        /// Makes every log call throw after recording (a broken logger must not break requests).
        /// </summary>
        public bool ThrowOnLog { get; set; }

        public IReadOnlyList<HttpAttemptContext> Attempts => _attempts.ToList();

        public IReadOnlyList<HttpOperationContext> Operations => _operations.ToList();

        public HttpAttemptContext LastAttempt => Attempts.LastOrDefault();


        public void LogAttempt(HttpAttemptContext attempt)
        {
            _attempts.Enqueue(attempt);
            if (ThrowOnLog) throw new InvalidOperationException("The test logger failed.");
        }

        public void LogOperation(HttpOperationContext operation)
        {
            _operations.Enqueue(operation);
            if (ThrowOnLog) throw new InvalidOperationException("The test logger failed.");
        }
    }
}
