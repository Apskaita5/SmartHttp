using A5Soft.Http.Diagnostics;
using A5Soft.Http.Diagnostics.Context;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace A5Soft.Http.SmokeTests
{
    /// <summary>
    /// Writes one line per attempt (--verbose).
    /// </summary>
    public sealed class ConsoleLogger : IHttpLogger
    {
        private static readonly object ConsoleLock = new object();

        public HttpLogPolicy Policy { get; } = new HttpLogPolicy();

        public void LogAttempt(HttpAttemptContext attempt)
        {
            var status = null == attempt.Response
                ? "no response"
                : attempt.Response.StatusCode == attempt.Response.TranslatedStatusCode
                    ? attempt.Response.StatusCode.ToString()
                    : $"{attempt.Response.StatusCode}->{attempt.Response.TranslatedStatusCode}";
            var line = $"        {attempt.Leg} #{attempt.Attempt} {attempt.Method} {attempt.Url} -> {status}, " +
                $"{attempt.Outcome}, {attempt.Duration?.TotalMilliseconds ?? 0:0} ms" +
                (attempt.ThrottleWait > TimeSpan.Zero ? $", throttle wait {attempt.ThrottleWait.TotalMilliseconds:0} ms" : "") +
                (attempt.NextDelay.HasValue ? $", retry in {attempt.NextDelay.Value.TotalMilliseconds:0} ms" : "");

            lock (ConsoleLock)
            {
                var color = Console.ForegroundColor;
                Console.ForegroundColor = ConsoleColor.DarkGray;
                Console.WriteLine(line);
                Console.ForegroundColor = color;
            }
        }

        public void LogOperation(HttpOperationContext operation) { }
    }

    /// <summary>
    /// Keeps the attempts with full details (request and response bodies), so a check can look at what
    /// a server answered to an upload; passes them on to the verbose logger if there is one.
    /// </summary>
    public sealed class CapturingLogger : IHttpLogger
    {
        private readonly IHttpLogger _next;
        private readonly ConcurrentQueue<HttpAttemptContext> _attempts = new ConcurrentQueue<HttpAttemptContext>();

        public CapturingLogger(IHttpLogger next) => _next = next;

        public HttpLogPolicy Policy { get; } = new HttpLogPolicy { SuccessDetailSampleRate = 1, MaxBodyChars = 1_000_000 };

        public IReadOnlyList<HttpAttemptContext> Attempts => _attempts.ToList();

        public void LogAttempt(HttpAttemptContext attempt)
        {
            _attempts.Enqueue(attempt);
            _next?.LogAttempt(attempt);
        }

        public void LogOperation(HttpOperationContext operation) => _next?.LogOperation(operation);
    }
}
