using A5Soft.Http.Diagnostics;
using A5Soft.Http.Diagnostics.Context;
using A5Soft.Http.Diagnostics.Throttling;
using A5Soft.Http.RealWorldTestConsole;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace A5Soft.Http.SmokeTests
{
    /// <summary>
    /// The smoke checks. Most go through the static <see cref="Http"/> methods and the built-in
    /// <see cref="HttpService.Default"/>, as an application would. The throttle checks use a service
    /// of their own, so that a throttle pause they cause does not slow down the other checks
    /// (in an application, such a service would be a singleton too).
    /// </summary>
    public sealed class Checks
    {
        private readonly string _baseUrl;
        private readonly IHttpLogger _logger;


        public Checks(string baseUrl, IHttpLogger logger)
        {
            _baseUrl = baseUrl;
            _logger = logger;
        }


        public IEnumerable<SmokeCheck> All()
        {
            return new[]
            {
                new SmokeCheck("Basics", "GET with browser-like headers and a query", GetAsync),
                new SmokeCheck("Basics", "POST JSON", PostJsonAsync),
                new SmokeCheck("Basics", "gzip response is decompressed", () => CompressedAsync("/gzip", "gzipped")),
                new SmokeCheck("Basics", "deflate response is decompressed", () => CompressedAsync("/deflate", "deflated")),
                new SmokeCheck("Basics", "UTF-8 page decodes cleanly", Utf8Async),
                new SmokeCheck("Basics", "custom streamed read", CustomReadAsync),
                new SmokeCheck("Basics", "Set-Cookie is parsed", CookiesAsync),
                new SmokeCheck("Basics", "redirect is not followed", RedirectAsync),

                new SmokeCheck("Download", "to a file (known length)", DownloadToFileAsync),
                new SmokeCheck("Download", "chunked, no Content-Length", ChunkedDownloadAsync),
                new SmokeCheck("Download", "binary image", ImageDownloadAsync),

                new SmokeCheck("Failures", "404 is not retried", NotFoundAsync),
                new SmokeCheck("Failures", "503 is retried, then reported", UnavailableAsync),
                new SmokeCheck("Failures", "unknown host is a network failure", UnknownHostAsync),

                new SmokeCheck("Timeouts", "attempt timeout on a slow response", AttemptTimeoutAsync),
                new SmokeCheck("Timeouts", "idle timeout on a stalled body", StalledBodyAsync),
                new SmokeCheck("Timeouts", "slow but steady body completes", SteadyBodyAsync),

                new SmokeCheck("Throttle", "exhausted rate limit pauses the host", RateLimitPauseAsync),
                new SmokeCheck("Throttle", "minimum interval rule spaces requests", MinIntervalAsync),

                new SmokeCheck("Forward", "raw upload", RawForwardAsync),
                new SmokeCheck("Forward", "multipart upload", MultipartForwardAsync),
                new SmokeCheck("Forward", "disallowed MIME type is rejected", RejectedForwardAsync)
            };
        }


        #region Basics

        private async Task<string> GetAsync()
        {
            var response = await Request(HttpMethod.Get, "/get?city=Vilnius").SendAsync(Options());

            Expect(response.StatusCode == 200, $"status {response.StatusCode}");
            Expect(response.Response.Contains("Vilnius"), "the query was not echoed");
            Expect(response.Response.Contains("Mozilla/5.0"), "the browser-like User-Agent was not echoed");
            return $"{response.Response.Length} chars";
        }

        private async Task<string> PostJsonAsync()
        {
            var response = await Request(HttpMethod.Post, "/post",
                () => new StringContent("{\"name\":\"Jonas\"}", Encoding.UTF8, "application/json")).SendAsync(Options());

            Expect(response.Response.Contains("Jonas"), "the JSON body was not echoed");
            Expect(response.Response.Contains("application/json"), "the content type was not echoed");
            return "body echoed";
        }

        private async Task<string> CompressedAsync(string path, string marker)
        {
            var response = await Request(HttpMethod.Get, path).SendAsync(Options());

            Expect(response.Response.TrimStart().StartsWith("{"), "the body is not JSON - not decompressed?");
            Expect(response.Response.Contains(marker), $"\"{marker}\" not found");
            return "decompressed by the handler";
        }

        private async Task<string> Utf8Async()
        {
            var response = await Request(HttpMethod.Get, "/encoding/utf8").SendAsync(Options());

            Expect(response.Response.Length > 1000, $"only {response.Response.Length} chars");
            Expect(response.Response.IndexOf('�') < 0, "replacement characters found - decoded with a wrong encoding");
            Expect(response.Response.Any(c => c > 0x2000), "no characters beyond Latin found");
            return $"{response.Response.Length} chars, Content-Type {Header(response, "Content-Type")}";
        }

        private async Task<string> CustomReadAsync()
        {
            var length = await Request(HttpMethod.Get, "/json").SendAsync(async (message, ct) =>
            {
                using (var stream = await message.Content.ReadAsStreamAsync())
                using (var copy = new MemoryStream())
                {
                    await stream.CopyToAsync(copy, ct);
                    return copy.Length;
                }
            }, Options());

            Expect(length > 0, "the body was empty");
            return $"{length} bytes";
        }

        private async Task<string> CookiesAsync()
        {
            var options = Options();
            options.ExpectedOkStatusCodes = new[] { HttpStatusCode.OK, HttpStatusCode.Found };

            var response = await Request(HttpMethod.Get, "/cookies/set?session=abc&city=Vilnius").SendAsync(options);

            Expect(response.Cookies.TryGetValue("session", out var session) && session == "abc",
                $"cookies: {string.Join("; ", response.Cookies.Select(c => c.Key + "=" + c.Value))}");
            Expect(response.Cookies.ContainsKey("city"), "the second cookie is missing");
            return $"{response.Cookies.Count} cookies, status {response.StatusCode}";
        }

        private async Task<string> RedirectAsync()
        {
            var ex = await ExpectFailureAsync(() => Request(HttpMethod.Get, "/redirect/1").SendAsync(Options()));

            Expect(ex.Status == 302, $"status {ex.Status}");
            Expect(!ex.IsTransient, "a redirect was classified as transient");
            return "302 reported, not followed";
        }

        #endregion

        #region Download

        private async Task<string> DownloadToFileAsync()
        {
            var path = Path.Combine(Path.GetTempPath(), $"a5soft-smoke-{Guid.NewGuid():N}.bin");
            try
            {
                await Request(HttpMethod.Get, "/bytes/200000?seed=42").DownloadToFileAsync(path, Options());

                var length = new FileInfo(path).Length;
                Expect(length == 200_000, $"{length} bytes");
                Expect(!File.Exists(path + ".partial"), "the .partial file was left behind");
                return $"{length} bytes";
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        private async Task<string> ChunkedDownloadAsync()
        {
            var target = new MemoryStream();

            await Request(HttpMethod.Get, "/stream-bytes/200000?chunk_size=8192&seed=42")
                .DownloadAsync(ct => Task.FromResult<Stream>(target), Options());

            var length = target.ToArray().Length;
            Expect(length == 200_000, $"{length} bytes");
            return $"{length} bytes";
        }

        private async Task<string> ImageDownloadAsync()
        {
            var target = new MemoryStream();

            await Request(HttpMethod.Get, "/image/png").DownloadAsync(ct => Task.FromResult<Stream>(target), Options());

            var bytes = target.ToArray();
            Expect(bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == (byte)'P' && bytes[2] == (byte)'N' && bytes[3] == (byte)'G',
                "not a PNG file");
            return $"{bytes.Length} bytes";
        }

        #endregion

        #region Failures

        private async Task<string> NotFoundAsync()
        {
            var ex = await ExpectFailureAsync(() => Request(HttpMethod.Get, "/status/404").SendAsync(Options(retries: 2)));

            Expect(ex.FailureKind == HttpFailureKind.StatusCode && ex.Status == 404, $"{ex.FailureKind} {ex.Status}");
            Expect(!ex.IsTransient && ex.RetryAttempts == 0, $"transient {ex.IsTransient}, retries {ex.RetryAttempts}");
            return "not retried";
        }

        private async Task<string> UnavailableAsync()
        {
            var ex = await ExpectFailureAsync(() => Request(HttpMethod.Get, "/status/503").SendAsync(Options(retries: 2)));

            Expect(ex.Status == 503 && ex.IsTransient, $"status {ex.Status}, transient {ex.IsTransient}");
            Expect(ex.RetryAttempts == 2, $"{ex.RetryAttempts} retries");
            return "2 retries, then HttpException";
        }

        private async Task<string> UnknownHostAsync()
        {
            // .invalid never resolves (RFC 6761)
            Func<HttpRequestMessage> request = () => Http.NewRequest(HttpMethod.Get, "https://a5soft-smoke.invalid/");
            var ex = await ExpectFailureAsync(() => request.SendAsync(Options()));

            Expect(ex.FailureKind == HttpFailureKind.Network, $"{ex.FailureKind}");
            return FirstLine(ex.InnerException?.Message);
        }

        #endregion

        #region Timeouts

        private async Task<string> AttemptTimeoutAsync()
        {
            var options = Options();
            options.AttemptTimeout = TimeSpan.FromSeconds(1);
            var watch = Stopwatch.StartNew();

            var ex = await ExpectFailureAsync(() => Request(HttpMethod.Get, "/delay/5").SendAsync(options));

            Expect(ex.FailureKind == HttpFailureKind.Timeout, $"{ex.FailureKind}");
            Expect(watch.Elapsed < TimeSpan.FromSeconds(3), $"took {watch.Elapsed.TotalSeconds:0.0} s");
            return $"timed out after {watch.Elapsed.TotalSeconds:0.0} s";
        }

        private async Task<string> StalledBodyAsync()
        {
            // 5 bytes over 5 s: the headers come at once, then a byte a second - longer than the idle timeout
            var options = Options();
            options.ReadIdleTimeout = TimeSpan.FromMilliseconds(500);

            var ex = await ExpectFailureAsync(() => Request(HttpMethod.Get, "/drip?numbytes=5&duration=5&delay=0")
                .DownloadAsync(ct => Task.FromResult<Stream>(new MemoryStream()), options));

            Expect(ex.FailureKind == HttpFailureKind.Timeout, $"{ex.FailureKind}: {FirstLine(ex.Message)}");
            return "idle timeout detected";
        }

        private async Task<string> SteadyBodyAsync()
        {
            // 10 bytes over 2 s: a byte every 200 ms, well within the idle timeout
            var options = Options();
            options.ReadIdleTimeout = TimeSpan.FromSeconds(1);
            var target = new MemoryStream();

            await Request(HttpMethod.Get, "/drip?numbytes=10&duration=2&delay=0")
                .DownloadAsync(ct => Task.FromResult<Stream>(target), options);

            Expect(target.ToArray().Length == 10, $"{target.ToArray().Length} bytes");
            return "10 bytes in 2 s";
        }

        #endregion

        #region Throttle

        private async Task<string> RateLimitPauseAsync()
        {
            var service = NewService();

            // the server says: no requests left, the budget resets in 2 s
            await service.SendAsync(Request(HttpMethod.Get, "/response-headers?RateLimit-Remaining=0&RateLimit-Reset=2"),
                Options());
            var watch = Stopwatch.StartNew();
            await service.SendAsync(Request(HttpMethod.Get, "/get"), Options());

            Expect(watch.Elapsed > TimeSpan.FromSeconds(1.5), $"the next request waited only {watch.Elapsed.TotalSeconds:0.0} s");
            return $"next request waited {watch.Elapsed.TotalSeconds:0.0} s";
        }

        private async Task<string> MinIntervalAsync()
        {
            var service = NewService(new HttpThrottleRule("smoke-spacing", baseUrl: _baseUrl,
                minInterval: TimeSpan.FromMilliseconds(500)));
            var watch = Stopwatch.StartNew();

            await Task.WhenAll(Enumerable.Range(1, 3)
                .Select(i => service.SendAsync(Request(HttpMethod.Get, $"/get?n={i}"), Options())));

            Expect(watch.Elapsed > TimeSpan.FromSeconds(0.9), $"3 requests took only {watch.Elapsed.TotalSeconds:0.0} s");
            return $"3 requests in {watch.Elapsed.TotalSeconds:0.0} s";
        }

        #endregion

        #region Forward

        private async Task<string> RawForwardAsync()
        {
            var logger = new CapturingLogger(_logger);

            await Request(HttpMethod.Get, "/image/png").ForwardFileAsync(Request(HttpMethod.Post, "/anything/upload"),
                new ForwardFileSettings("image/*") { DownloadOptions = Options(logger: logger), UploadOptions = Options(logger: logger) });

            var echo = UploadEcho(logger);
            Expect(echo.Contains("image/png"), "the upload's Content-Type was not echoed");
            Expect(echo.Contains("data:"), "the uploaded data was not echoed");
            var length = logger.Attempts.First(a => a.Leg == HttpRequestLeg.Download).Response.ContentLength;
            return length.HasValue ? $"{length} bytes forwarded" : "forwarded (length unknown)";
        }

        private async Task<string> MultipartForwardAsync()
        {
            var logger = new CapturingLogger(_logger);

            await Request(HttpMethod.Get, "/image/png").ForwardFileAsync(Request(HttpMethod.Post, "/anything/upload"),
                new ForwardFileSettings("image/png")
                {
                    UploadMode = UploadMode.Multipart,
                    MultipartFieldName = "picture",
                    MultipartFileName = "smoke.png",
                    DownloadOptions = Options(logger: logger),
                    UploadOptions = Options(logger: logger)
                });

            var echo = UploadEcho(logger);
            Expect(echo.Contains("\"files\"") && echo.Contains("picture"), "the file part was not echoed");
            return "file part echoed";
        }

        private async Task<string> RejectedForwardAsync()
        {
            var ex = await ExpectFailureAsync(() => Request(HttpMethod.Get, "/html")
                .ForwardFileAsync(Request(HttpMethod.Post, "/anything/upload"), new ForwardFileSettings("image/*")
                {
                    DownloadOptions = Options(retries: 2),
                    UploadOptions = Options(retries: 2)
                }));

            Expect(ex.FailureKind == HttpFailureKind.ContentType, $"{ex.FailureKind}");
            Expect(!string.IsNullOrEmpty(ex.Response), "the rejected HTML was not reported");
            return "text/html rejected, body reported";
        }

        private static string UploadEcho(CapturingLogger logger)
        {
            var upload = logger.Attempts.LastOrDefault(a => a.Leg == HttpRequestLeg.Upload);
            Expect(null != upload, "no upload attempt was logged");
            Expect(upload.Outcome.IsSuccess, $"the upload failed: {upload.Outcome}");
            return upload.Details?.ResponseBody?.Text ?? string.Empty;
        }

        #endregion

        #region Helpers

        private Func<HttpRequestMessage> Request(HttpMethod method, string path, Func<HttpContent> content = null)
        {
            return () =>
            {
                var request = Http.NewRequest(method, _baseUrl + path);
                if (null != content) request.Content = content();
                return request;
            };
        }

        /// <summary>
        /// Retries with a short, polite delay (the default policy's decisions, 250 ms between attempts).
        /// </summary>
        private HttpRequestOptions Options(int retries = 0, IHttpLogger logger = null)
        {
            return new HttpRequestOptions
            {
                Retries = retries,
                RetryPolicy = QuickRetryPolicy.Instance,
                Logger = logger ?? _logger
            };
        }

        private static HttpService NewService(params HttpThrottleRule[] rules)
        {
            var handler = new HttpClientHandler
            {
                UseCookies = false,
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            return new HttpService(new HttpClient(handler), null,
                rules.Length > 0 ? new StaticHttpThrottleRuleProvider(rules) : null);
        }

        private static async Task<HttpException> ExpectFailureAsync(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (HttpException ex)
            {
                return ex;
            }

            throw new SmokeCheckFailedException("expected an HttpException, but the call succeeded");
        }

        private static void Expect(bool condition, string failure)
        {
            if (!condition) throw new SmokeCheckFailedException(failure);
        }

        private static string Header(HttpResponse response, string name)
        {
            return response.Headers.TryGetValue(name, out var value) ? value : "-";
        }

        private static string FirstLine(string value)
        {
            if (string.IsNullOrEmpty(value)) return value;
            var end = value.IndexOfAny(new[] { '\r', '\n' });
            return end < 0 ? value : value.Substring(0, end);
        }

        #endregion
    }

    /// <summary>
    /// The decisions of <see cref="DefaultHttpRetryPolicy"/>, with a fixed short delay.
    /// </summary>
    public sealed class QuickRetryPolicy : IHttpRetryPolicy
    {
        public static readonly QuickRetryPolicy Instance = new QuickRetryPolicy();

        public TimeSpan? GetRetryDelay(HttpAttemptContext failedAttempt)
        {
            return DefaultHttpRetryPolicy.Instance.GetRetryDelay(failedAttempt).HasValue
                ? TimeSpan.FromMilliseconds(250)
                : (TimeSpan?)null;
        }
    }
}
