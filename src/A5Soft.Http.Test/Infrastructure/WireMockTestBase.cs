using System;
using System.Collections.Generic;
using System.Linq;
using WireMock.Server;

namespace A5Soft.Http.Tests.Infrastructure
{
    /// <summary>
    /// Starts a WireMock.Net server on a free localhost port for each test (xUnit creates a new instance
    /// of the test class per test), so mappings, scenario states and request logs never leak between tests.
    /// </summary>
    public abstract class WireMockTestBase : IDisposable
    {
        protected WireMockTestBase()
        {
            Server = WireMockServer.Start();
        }


        protected WireMockServer Server { get; }


        protected string Url(string path) => Server.Url.TrimEnd('/') + path;

        /// <summary>
        /// The requests the server received for the path, in the order of arrival.
        /// </summary>
        protected IReadOnlyList<ReceivedRequest> Received(string path)
        {
            return Server.LogEntries
                .Where(e => e.RequestMessage.Path == path)
                .OrderBy(e => e.RequestMessage.DateTime)
                .Select(e => new ReceivedRequest(
                    e.RequestMessage.Method,
                    e.RequestMessage.Path,
                    e.RequestMessage.Headers?.ToDictionary(h => h.Key, h => string.Join(", ", h.Value),
                        StringComparer.OrdinalIgnoreCase)
                        ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                    e.RequestMessage.BodyAsBytes ?? Array.Empty<byte>()))
                .ToList();
        }

        public virtual void Dispose()
        {
            Server.Stop();
            Server.Dispose();
        }
    }

    /// <summary>
    /// A request as the WireMock server received it.
    /// </summary>
    public sealed class ReceivedRequest
    {
        public ReceivedRequest(string method, string path, IReadOnlyDictionary<string, string> headers, byte[] body)
        {
            Method = method;
            Path = path;
            Headers = headers;
            Body = body;
        }

        public string Method { get; }

        public string Path { get; }

        /// <summary>
        /// Header values joined with ", "; names are case-insensitive.
        /// </summary>
        public IReadOnlyDictionary<string, string> Headers { get; }

        public byte[] Body { get; }
    }
}
