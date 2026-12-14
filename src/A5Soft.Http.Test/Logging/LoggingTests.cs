using A5Soft.Http.Diagnostics.Context;
using A5Soft.Http.Tests.Infrastructure;
using FluentAssertions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace A5Soft.Http.Tests.Logging
{
    /// <summary>
    /// Group 7: what the logger receives - attempts, the operation, and the captured details.
    /// </summary>
    public sealed class LoggingTests
    {
        private const string Url = "http://log.test/api/items/42?filter=new&page=2";


        private static Func<HttpRequestMessage> JsonPost(string json = "{\"name\":\"Jonas\"}")
        {
            return () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Post, Url)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
                request.Headers.Add("X-Test", "yes");
                return request.AddCookies(new Dictionary<string, string> { ["session"] = "abc" });
            };
        }


        [Fact]
        public async Task A_success_logs_one_attempt_and_the_operation_without_details()
        {
            var logger = new RecordingLogger();
            var handler = new FakeHandler(request => Responses.Ok("{\"id\":42}"));

            await TestServices.With(handler, TestServices.Options(logger: logger)).SendAsync(JsonPost());

            var attempt = logger.Attempts.Should().ContainSingle().Which;
            attempt.Outcome.IsSuccess.Should().BeTrue();
            attempt.Leg.Should().Be(HttpRequestLeg.Single);
            attempt.Method.Should().Be("POST");
            attempt.Url.BaseUrl.Should().Be("http://log.test");
            attempt.Url.Path.Should().Be("/api/items/42");
            attempt.Url.PathTemplate.Should().Be("/api/items/{id}");
            attempt.Url.Query.Select(q => $"{q.Key}={q.Value}").Should().Equal("filter=new", "page=2");
            attempt.Response.StatusCode.Should().Be(200);
            attempt.Response.Headers.Should().NotBeNull("the headers are kept whenever a logger is set");
            attempt.Duration.Should().NotBeNull();
            attempt.Details.Should().BeNull("success details are sampled, and the sample rate is 0");

            var operation = logger.Operations.Should().ContainSingle().Which;
            operation.Kind.Should().Be(HttpOperationKind.Send);
            operation.Succeeded.Should().BeTrue();
            operation.Attempts.Should().ContainSingle().Which.Should().BeSameAs(attempt);
            operation.Duration.Should().NotBeNull();
        }

        [Fact]
        public async Task A_sampled_success_captures_request_and_response_details()
        {
            var logger = new RecordingLogger(successDetailSampleRate: 1);
            var handler = new FakeHandler(request => Responses.Ok("{\"id\":42}"));

            await TestServices.With(handler, TestServices.Options(logger: logger)).SendAsync(JsonPost());

            var details = logger.LastAttempt.Details;
            details.Should().NotBeNull();
            details.RequestHeaders.Should().ContainKey("X-Test");
            details.RequestCookies.Should().ContainKey("session").WhoseValue.Should().Be("abc");
            details.RequestBody.Kind.Should().Be(HttpBodyKind.Text);
            details.RequestBody.Text.Should().Be("{\"name\":\"Jonas\"}");
            details.RequestBody.ContentType.Should().StartWith("application/json");
            details.ResponseBody.Text.Should().Be("{\"id\":42}");
        }

        [Fact]
        public async Task Failed_attempts_are_logged_with_details_and_retry_decisions()
        {
            var logger = new RecordingLogger();
            var handler = new FakeHandler(request => Responses.Status(500, "server exploded"));

            Func<Task> act = () => TestServices.With(handler, TestServices.Options(retries: 1, logger)).SendAsync(JsonPost());

            await act.Should().ThrowAsync<HttpException>();
            logger.Attempts.Should().HaveCount(2);
            logger.Attempts[0].NextDelay.Should().Be(FastRetryPolicy.Delay);
            logger.Attempts[1].NextDelay.Should().BeNull("no retry follows the last attempt");
            logger.Attempts.Should().OnlyContain(a => a.Details != null && a.ErrorResponse == "server exploded");
            logger.Attempts[1].Details.ResponseBody.Text.Should().Be("server exploded");
            logger.Operations.Should().ContainSingle().Which.Succeeded.Should().BeFalse();
        }

        [Fact]
        public async Task Long_bodies_are_truncated_to_the_policy_limit()
        {
            var logger = new RecordingLogger(successDetailSampleRate: 1, maxBodyChars: 10);
            var handler = new FakeHandler(request => Responses.Ok(new string('r', 50)));

            await TestServices.With(handler, TestServices.Options(logger: logger))
                .SendAsync(JsonPost(new string('q', 100)));

            var details = logger.LastAttempt.Details;
            details.RequestBody.Text.Should().HaveLength(10);
            details.RequestBody.IsTruncated.Should().BeTrue();
            details.RequestBody.Length.Should().Be(100);
            details.ResponseBody.Text.Should().HaveLength(10);
            details.ResponseBody.IsTruncated.Should().BeTrue();
            details.ResponseBody.Length.Should().Be(50);
        }

        [Fact]
        public async Task File_parts_are_logged_as_placeholders()
        {
            var logger = new RecordingLogger(successDetailSampleRate: 1);
            var handler = new FakeHandler(request => Responses.Ok());

            await TestServices.With(handler, TestServices.Options(logger: logger)).SendAsync(() =>
            {
                var file = new StreamContent(new MemoryStream(Responses.Pattern(2048)));
                file.Headers.ContentType = MediaTypeHeaderValue.Parse("application/pdf");
                return new HttpRequestMessage(HttpMethod.Post, Url)
                {
                    Content = new MultipartFormDataContent
                    {
                        { new StringContent("a note"), "comment" },
                        { file, "document", "contract.pdf" }
                    }
                };
            });

            var body = logger.LastAttempt.Details.RequestBody;
            body.Kind.Should().Be(HttpBodyKind.Multipart);
            var comment = body.Parts.Single(p => p.Name == "comment");
            comment.IsFile.Should().BeFalse();
            comment.Text.Should().Be("a note");
            var document = body.Parts.Single(p => p.Name == "document");
            document.IsFile.Should().BeTrue();
            document.FileName.Should().Be("contract.pdf");
            document.ContentType.Should().Be("application/pdf");
            document.Text.Should().BeNull("file content is never logged");
        }

        [Fact]
        public async Task Form_bodies_are_captured_as_forms()
        {
            var logger = new RecordingLogger(successDetailSampleRate: 1);
            var handler = new FakeHandler(request => Responses.Ok());

            await TestServices.With(handler, TestServices.Options(logger: logger)).SendAsync(() =>
                new HttpRequestMessage(HttpMethod.Post, Url)
                {
                    Content = new Dictionary<string, string> { ["user"] = "jonas" }.ToFormUrlEncodedContent()
                });

            var body = logger.LastAttempt.Details.RequestBody;
            body.Kind.Should().Be(HttpBodyKind.Form);
            body.Text.Should().Be("user=jonas");
        }

        [Fact]
        public async Task A_failing_logger_does_not_break_the_request()
        {
            var logger = new RecordingLogger { ThrowOnLog = true };
            var handler = new FakeHandler(request => Responses.Ok("fine"));

            var response = await TestServices.With(handler, TestServices.Options(logger: logger))
                .SendAsync(TestServices.Get(Url));

            response.Response.Should().Be("fine");
            logger.Attempts.Should().HaveCount(1);
            logger.Operations.Should().HaveCount(1);
        }

        [Fact]
        public async Task A_downloaded_body_is_logged_as_a_placeholder()
        {
            var logger = new RecordingLogger(successDetailSampleRate: 1);
            var handler = new FakeHandler(request => Responses.Bytes(Responses.Pattern(1000), "image/png"));

            await TestServices.With(handler, TestServices.Options(logger: logger))
                .DownloadAsync(TestServices.Get(Url), ct => Task.FromResult<Stream>(new MemoryStream()));

            var responseBody = logger.LastAttempt.Details.ResponseBody;
            responseBody.Kind.Should().Be(HttpBodyKind.Placeholder);
            responseBody.ContentType.Should().Be("image/png");
            responseBody.Length.Should().Be(1000);
            logger.Operations.Single().Kind.Should().Be(HttpOperationKind.Download);
        }

        [Fact]
        public void The_sample_rate_is_kept_within_0_and_1()
        {
            var policy = new RecordingLogger().Policy;

            policy.SuccessDetailSampleRate = 5;
            policy.SuccessDetailSampleRate.Should().Be(1);
            policy.SuccessDetailSampleRate = -1;
            policy.SuccessDetailSampleRate.Should().Be(0);
            policy.SuccessDetailSampleRate = double.NaN;
            policy.SuccessDetailSampleRate.Should().Be(0);
        }
    }
}
