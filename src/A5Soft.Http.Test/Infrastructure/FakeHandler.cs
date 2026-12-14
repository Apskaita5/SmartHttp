using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace A5Soft.Http.Tests.Infrastructure
{
    /// <summary>
    /// An in-process <see cref="HttpMessageHandler"/> that answers from a script instead of the network.
    /// Used for the cases a real server cannot produce on demand (a body that stalls or breaks off,
    /// an exception thrown by the transport) and for timing-sensitive throttle tests.
    /// </summary>
    public sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> _respond;
        private readonly ConcurrentQueue<RecordedRequest> _requests = new ConcurrentQueue<RecordedRequest>();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private int _count;
        private int _inFlight;
        private int _maxInFlight;


        /// <param name="respond">the response for a request; the int is the 1-based number of the request</param>
        public FakeHandler(Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> respond)
        {
            _respond = respond ?? throw new ArgumentNullException(nameof(respond));
        }

        public FakeHandler(Func<HttpRequestMessage, int, HttpResponseMessage> respond)
            : this((request, number, ct) => Task.FromResult(respond(request, number))) { }

        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
            : this((request, number, ct) => Task.FromResult(respond(request))) { }


        /// <summary>
        /// The requests received, in the order of arrival.
        /// </summary>
        public IReadOnlyList<RecordedRequest> Requests => _requests.OrderBy(r => r.Number).ToList();

        public int Count => Volatile.Read(ref _count);

        /// <summary>
        /// The largest number of requests that were inside the handler at the same time.
        /// </summary>
        public int MaxInFlight => Volatile.Read(ref _maxInFlight);


        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var number = Interlocked.Increment(ref _count);
            _requests.Enqueue(new RecordedRequest(number, request.Method, request.RequestUri, _clock.Elapsed));

            var inFlight = Interlocked.Increment(ref _inFlight);
            UpdateMax(inFlight);
            try
            {
                var response = await _respond(request, number, cancellationToken).ConfigureAwait(false);
                if (null == response.RequestMessage) response.RequestMessage = request;
                return response;
            }
            finally
            {
                Interlocked.Decrement(ref _inFlight);
            }
        }

        private void UpdateMax(int value)
        {
            while (true)
            {
                var current = Volatile.Read(ref _maxInFlight);
                if (value <= current || Interlocked.CompareExchange(ref _maxInFlight, value, current) == current)
                    return;
            }
        }
    }

    /// <summary>
    /// A request as the handler saw it; <see cref="ArrivedAt"/> is measured from the handler's creation.
    /// </summary>
    public sealed class RecordedRequest
    {
        public RecordedRequest(int number, HttpMethod method, Uri uri, TimeSpan arrivedAt)
        {
            Number = number;
            Method = method;
            Uri = uri;
            ArrivedAt = arrivedAt;
        }

        public int Number { get; }

        public HttpMethod Method { get; }

        public Uri Uri { get; }

        public string Path => Uri?.AbsolutePath;

        public TimeSpan ArrivedAt { get; }
    }
}
