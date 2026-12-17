using A5Soft.Http.Diagnostics.Throttling;
using A5Soft.Http.Logging.Dal.Internal;
using A5Soft.Http.Logging.Dal.Tests.Infrastructure;
using FluentAssertions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace A5Soft.Http.Logging.Dal.Tests
{
    /// <summary>
    /// The conversion of real log contexts to rows: the analysis columns, the details JSON and the redaction.
    /// </summary>
    public sealed class RecordFactoryTests
    {
        private static readonly HttpLogRecordFactory Factory = new HttpLogRecordFactory(new DalHttpLoggerOptions
        {
            AgentFactory = month => throw new NotSupportedException()
        });


        private static HttpResponseMessage Text(HttpStatusCode status, string body = "")
        {
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "text/plain") };
        }


        [Fact]
        public async Task A_success_fills_the_analysis_columns_without_details()
        {
            var source = await LogSource.RunAsync(
                () => new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/orders/1047?page=2"),
                (request, n) => Text(HttpStatusCode.OK, "fine"));
            var context = source.Attempts.Single();

            var record = Factory.CreateAttempt(context);

            record.OperationId.Should().Be(context.Operation.OperationId);
            record.Attempt.Should().Be(0);
            record.Leg.Should().Be("Single");
            record.Method.Should().Be("GET");
            record.Priority.Should().Be("Normal");
            record.Host.Should().Be("https://api.example.com");
            record.Endpoint.Should().Be("/orders/{id}");
            record.Path.Should().Be("/orders/1047");
            record.Status.Should().Be(200);
            record.Outcome.Should().Be("Success");
            record.ThrottleKey.Should().Be("https://api.example.com");
            record.ThrottleRule.Should().Be("default");
            record.DurationMs.Should().NotBeNull();
            record.StartedUtc.Kind.Should().Be(DateTimeKind.Unspecified);
            record.StartedUtc.Should().Be(context.StartedUtc.UtcDateTime);
            record.DetailsJson.Should().BeNull("successes are sampled and the sample rate is 0");
        }

        [Fact]
        public async Task A_failure_gets_details_with_secrets_redacted()
        {
            var source = await LogSource.RunAsync(() =>
            {
                var request = new HttpRequestMessage(HttpMethod.Post, "https://shop.example.com/login?token=abc123&page=2")
                {
                    Content = new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["user"] = "jonas", ["password"] = "s3cret"
                    })
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "BEARER-TOKEN");
                request.Headers.Add("Cookie", "session=SESSION-ID; lang=lt");
                request.Headers.Add("X-Trace", "trace-1");
                return request;
            }, (request, n) =>
            {
                var response = Text(HttpStatusCode.InternalServerError, "server exploded");
                response.Headers.Add("Set-Cookie", "session=NEW-SESSION; Path=/");
                return response;
            });

            var record = Factory.CreateAttempt(source.Attempts.Single());

            record.Outcome.Should().Be("StatusCode");
            record.Status.Should().Be(500);
            record.DetailsJson.Should().NotBeNull();
            record.DetailsJson.Should().NotContain("BEARER-TOKEN").And.NotContain("SESSION-ID")
                .And.NotContain("NEW-SESSION").And.NotContain("abc123").And.NotContain("s3cret");

            using (var json = JsonDocument.Parse(record.DetailsJson))
            {
                var root = json.RootElement;
                root.GetProperty("query").GetProperty("token").GetString().Should().Be("***");
                root.GetProperty("query").GetProperty("page").GetString().Should().Be("2");
                root.GetProperty("requestHeaders").GetProperty("Authorization").GetString().Should().Be("***");
                root.GetProperty("requestHeaders").GetProperty("X-Trace").GetString().Should().Be("trace-1");
                root.GetProperty("requestCookies").GetProperty("session").GetString().Should().Be("***");
                root.GetProperty("requestBody").GetProperty("kind").GetString().Should().Be("Form");
                root.GetProperty("requestBody").GetProperty("text").GetString().Should().Be("user=jonas&password=***");
                root.GetProperty("responseCookies").GetProperty("session").GetString().Should().Be("***");
                root.GetProperty("responseBody").GetProperty("text").GetString().Should().Be("server exploded");
            }
        }

        [Fact]
        public async Task Multipart_fields_are_redacted_and_files_stay_placeholders()
        {
            var source = await LogSource.RunAsync(() => new HttpRequestMessage(HttpMethod.Post, "https://files.example.com/upload")
            {
                Content = new MultipartFormDataContent
                {
                    { new StringContent("a note"), "comment" },
                    { new StringContent("s3cret"), "password" },
                    { new StreamContent(new MemoryStream(new byte[2048])), "file", "contract.pdf" }
                }
            }, (request, n) => Text(HttpStatusCode.BadRequest, "rejected"));

            var record = Factory.CreateAttempt(source.Attempts.Single());

            using (var json = JsonDocument.Parse(record.DetailsJson))
            {
                var parts = json.RootElement.GetProperty("requestBody").GetProperty("parts").EnumerateArray()
                    .ToDictionary(p => p.GetProperty("name").GetString());
                parts["comment"].GetProperty("text").GetString().Should().Be("a note");
                parts["password"].GetProperty("text").GetString().Should().Be("***");
                parts["file"].GetProperty("fileName").GetString().Should().Be("contract.pdf");
                parts["file"].TryGetProperty("text", out _).Should().BeFalse("file content is never logged");
            }
        }

        [Fact]
        public async Task A_network_failure_records_the_exception_types()
        {
            var source = await LogSource.RunAsync(
                () => new HttpRequestMessage(HttpMethod.Get, "https://down.example.com/"),
                (request, n) => throw new HttpRequestException("The response ended prematurely.", new IOException("reset")));

            var record = Factory.CreateAttempt(source.Attempts.Single());

            record.Outcome.Should().Be("Network");
            record.IsTransient.Should().BeTrue();
            record.BlamesServer.Should().BeTrue();
            record.ErrorType.Should().Be("HttpRequestException/IOException");
            record.Status.Should().BeNull();
            record.DetailsJson.Should().Contain("\"exception\"");
        }

        [Fact]
        public async Task Rate_limit_headers_fill_their_columns()
        {
            var source = await LogSource.RunAsync(
                () => new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/items"),
                (request, n) =>
                {
                    var response = Text(HttpStatusCode.OK, "[]");
                    response.Headers.TryAddWithoutValidation("X-RateLimit-Limit", "100");
                    response.Headers.TryAddWithoutValidation("X-RateLimit-Remaining", "0");
                    response.Headers.TryAddWithoutValidation("X-RateLimit-Reset", "30");
                    return response;
                });

            var record = Factory.CreateAttempt(source.Attempts.Single());

            record.RateLimitLimit.Should().Be(100);
            record.RateLimitRemaining.Should().Be(0);
            record.RateLimitResetUtc.Should().NotBeNull();
            (record.RateLimitResetUtc.Value - DateTime.UtcNow).TotalSeconds.Should().BeInRange(20, 31);
        }

        [Fact]
        public async Task A_throttle_rejection_records_the_estimate()
        {
            var source = new LogSource();
            var service = LogSource.CreateService((request, n) => Text(HttpStatusCode.OK), source, 0,
                new HttpThrottleRule("slow", minInterval: TimeSpan.FromSeconds(1)));
            var options = new HttpRequestOptions { Logger = source, MaxThrottleWait = TimeSpan.FromMilliseconds(100) };

            await LogSource.TrySendAsync(service, () => new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/1"), options);
            await LogSource.TrySendAsync(service, () => new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/2"), options);

            var record = Factory.CreateAttempt(source.Attempts.Single(a => a.Url.Path == "/2"));

            record.Outcome.Should().Be("Throttled");
            record.ThrottleRule.Should().Be("slow");
            record.ThrottleRejectReason.Should().NotBeNullOrEmpty();
            record.ThrottleLowerBoundMs.Should().BeGreaterThan(100);
            record.SentUtc.Should().BeNull();
            record.Status.Should().BeNull();
        }

        [Fact]
        public async Task An_operation_summarizes_its_attempts()
        {
            var source = await LogSource.RunAsync(
                () => new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/orders/7"),
                (request, n) => n == 1 ? Text(HttpStatusCode.ServiceUnavailable) : Text(HttpStatusCode.OK, "ok"),
                retries: 2);

            var record = Factory.CreateOperation(source.Operations.Single());

            record.Kind.Should().Be("Send");
            record.Attempts.Should().Be(2);
            record.Succeeded.Should().BeTrue();
            record.FinalOutcome.Should().Be("Success");
            record.FinalStatus.Should().Be(200);
            record.Host.Should().Be("https://api.example.com");
            record.Endpoint.Should().Be("/orders/{id}");
            record.RetryDelayMs.Should().BeGreaterThan(0);
            source.Attempts.Select(a => Factory.CreateAttempt(a).NextDelayMs).Should().Equal(5, null);
        }

        [Theory]
        [InlineData("2026-12-31T23:59:59+00:00", 2026, 12)]
        [InlineData("2027-01-01T02:00:00+04:00", 2026, 12)]     // 22:00 UTC on 31 December
        [InlineData("2027-01-01T00:00:00+00:00", 2027, 1)]
        public void An_operation_goes_to_the_UTC_month_it_started(string started, int year, int month)
        {
            var result = HttpLogRecordFactory.MonthOf(DateTimeOffset.Parse(started));

            result.Should().Be(new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc));
        }

        [Fact]
        public void The_JSON_writer_escapes_text()
        {
            var text = new JsonText().BeginObject()
                .Property("quote", "say \"hi\"\\")
                .Property("control", "line1\nline2\t\u0001")
                .Property("none", (string)null)
                .Property("count", 3)
                .Name("list").BeginArray().Value("a").Value(true).EndArray()
                .EndObject().ToString();

            using (var json = JsonDocument.Parse(text))
            {
                json.RootElement.GetProperty("quote").GetString().Should().Be("say \"hi\"\\");
                json.RootElement.GetProperty("control").GetString().Should().Be("line1\nline2\t\u0001");
                json.RootElement.GetProperty("none").ValueKind.Should().Be(JsonValueKind.Null);
                json.RootElement.GetProperty("count").GetInt32().Should().Be(3);
                json.RootElement.GetProperty("list").GetArrayLength().Should().Be(2);
            }
        }
    }
}
