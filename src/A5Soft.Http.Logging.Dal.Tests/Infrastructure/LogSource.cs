using A5Soft.Http.Diagnostics;
using A5Soft.Http.Diagnostics.Context;
using A5Soft.Http.Diagnostics.Throttling;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace A5Soft.Http.Logging.Dal.Tests.Infrastructure
{
    /// <summary>
    /// Produces real log contexts: runs requests through the library against a scripted handler
    /// and keeps what the logger receives.
    /// </summary>
    public sealed class LogSource : IHttpLogger
    {
        private readonly ConcurrentQueue<HttpAttemptContext> _attempts = new ConcurrentQueue<HttpAttemptContext>();
        private readonly ConcurrentQueue<HttpOperationContext> _operations = new ConcurrentQueue<HttpOperationContext>();


        public LogSource(double successDetailSampleRate = 0)
        {
            Policy = new HttpLogPolicy { SuccessDetailSampleRate = successDetailSampleRate };
        }


        public HttpLogPolicy Policy { get; }

        public IReadOnlyList<HttpAttemptContext> Attempts => _attempts.ToList();

        public IReadOnlyList<HttpOperationContext> Operations => _operations.ToList();

        public void LogAttempt(HttpAttemptContext attempt) => _attempts.Enqueue(attempt);

        public void LogOperation(HttpOperationContext operation) => _operations.Enqueue(operation);


        /// <summary>
        /// Sends a request (with retries) through a new service whose handler answers with the script.
        /// Failures are swallowed: the point is what gets logged.
        /// </summary>
        public static async Task<LogSource> RunAsync(Func<HttpRequestMessage> request,
            Func<HttpRequestMessage, int, HttpResponseMessage> respond, int retries = 0,
            double successDetailSampleRate = 0, params HttpThrottleRule[] rules)
        {
            var source = new LogSource(successDetailSampleRate);
            var service = CreateService(respond, source, retries, rules);
            await TrySendAsync(service, request).ConfigureAwait(false);
            return source;
        }

        public static HttpService CreateService(Func<HttpRequestMessage, int, HttpResponseMessage> respond,
            IHttpLogger logger, int retries = 0, params HttpThrottleRule[] rules)
        {
            var options = new HttpRequestOptions
            {
                Retries = retries,
                RetryPolicy = new QuickRetryPolicy(),
                Logger = logger
            };
            return new HttpService(new HttpClient(new ScriptedHandler(respond)), options,
                rules?.Length > 0 ? new StaticHttpThrottleRuleProvider(rules) : null);
        }

        public static async Task TrySendAsync(IHttpService service, Func<HttpRequestMessage> request,
            IHttpRequestOptions options = null)
        {
            try
            {
                await service.SendAsync(request, options).ConfigureAwait(false);
            }
            catch (HttpException)
            {
                // expected for failing scripts
            }
        }


        /// <summary>
        /// The default policy's decisions with a 5 ms delay.
        /// </summary>
        private sealed class QuickRetryPolicy : DefaultHttpRetryPolicy
        {
            public override TimeSpan? GetRetryDelay(HttpAttemptContext failedAttempt)
            {
                return base.GetRetryDelay(failedAttempt).HasValue ? TimeSpan.FromMilliseconds(5) : (TimeSpan?)null;
            }
        }
    }

    /// <summary>
    /// Answers requests from a script: (request, 1-based request number) - response.
    /// </summary>
    public sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, int, HttpResponseMessage> _respond;
        private int _count;

        public ScriptedHandler(Func<HttpRequestMessage, int, HttpResponseMessage> respond) => _respond = respond;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = _respond(request, Interlocked.Increment(ref _count));
            if (null == response.RequestMessage) response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }
}
