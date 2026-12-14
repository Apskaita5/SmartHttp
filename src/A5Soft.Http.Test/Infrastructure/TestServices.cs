using A5Soft.Http.Diagnostics.Throttling;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;

namespace A5Soft.Http.Tests.Infrastructure
{
    /// <summary>
    /// Creates a new <see cref="HttpService"/> for each test, so that tests never share the static default
    /// service or a throttle (production code keeps one service per client; tests deliberately don't).
    /// </summary>
    public static class TestServices
    {
        /// <summary>
        /// A service that talks to a real server (WireMock.Net), configured like the built-in default.
        /// </summary>
        public static HttpService Real(IHttpRequestOptions options = null, TimeSpan? clientTimeout = null,
            IEnumerable<HttpThrottleRule> rules = null,
            IReadOnlyDictionary<string, IHttpThrottleAdvisor> advisors = null)
        {
            var client = new HttpClient(RealHandler());
            if (clientTimeout.HasValue) client.Timeout = clientTimeout.Value;
            return new HttpService(client, options ?? Options(), ToProvider(rules), advisors);
        }

        /// <summary>
        /// A service that uses the scripted handler given instead of the network.
        /// </summary>
        public static HttpService With(HttpMessageHandler handler, IHttpRequestOptions options = null,
            IEnumerable<HttpThrottleRule> rules = null,
            IReadOnlyDictionary<string, IHttpThrottleAdvisor> advisors = null)
        {
            return new HttpService(new HttpClient(handler), options ?? Options(), ToProvider(rules), advisors);
        }

        public static HttpClientHandler RealHandler()
        {
            return new HttpClientHandler
            {
                UseCookies = false,
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
        }

        /// <summary>
        /// Options for fast tests: the given number of retries with a few milliseconds between them.
        /// </summary>
        public static HttpRequestOptions Options(int retries = 0, RecordingLogger logger = null)
        {
            return new HttpRequestOptions
            {
                Retries = retries,
                RetryPolicy = FastRetryPolicy.Instance,
                Logger = logger
            };
        }

        public static Func<HttpRequestMessage> Get(string url)
        {
            return () => new HttpRequestMessage(HttpMethod.Get, url);
        }

        public static Func<HttpRequestMessage> Post(string url, string json = "{}")
        {
            return () => new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }

        private static IHttpThrottleRuleProvider ToProvider(IEnumerable<HttpThrottleRule> rules)
        {
            return null == rules ? null : new StaticHttpThrottleRuleProvider(rules);
        }
    }
}
