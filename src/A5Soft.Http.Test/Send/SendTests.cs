using A5Soft.Http.Tests.Infrastructure;
using FluentAssertions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using Xunit;

namespace A5Soft.Http.Tests.Send
{
    /// <summary>
    /// Group 1: sending a request and reading the response over a real connection.
    /// </summary>
    public sealed class SendTests : WireMockTestBase
    {
        [Fact]
        public async Task Send_returns_body_status_and_headers()
        {
            Server.Given(Request.Create().WithPath("/hello").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(200)
                    .WithHeader("Content-Type", "text/plain; charset=utf-8")
                    .WithHeader("X-Custom", "yes")
                    .WithBody("Labas, pasauli"));

            var response = await TestServices.Real().SendAsync(TestServices.Get(Url("/hello")));

            response.StatusCode.Should().Be(200);
            response.TranslatedStatusCode.Should().Be(200);
            response.Response.Should().Be("Labas, pasauli");
            response.Headers.Should().ContainKey("X-Custom").WhoseValue.Should().Be("yes");
            response.GetHeaderValues("x-custom").Should().Equal("yes");
        }

        [Fact]
        public async Task Custom_expected_status_codes_make_a_404_a_success()
        {
            Server.Given(Request.Create().WithPath("/missing").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(404).WithBody("not here"));
            var options = TestServices.Options();
            options.ExpectedOkStatusCodes = new[] { HttpStatusCode.OK, HttpStatusCode.NotFound };

            var response = await TestServices.Real(options).SendAsync(TestServices.Get(Url("/missing")));

            response.StatusCode.Should().Be(404);
            response.Response.Should().Be("not here");
        }

        [Fact]
        public async Task A_status_code_map_translates_before_the_retry_decision()
        {
            Server.Given(Request.Create().WithPath("/flaky").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(404).WithBody("try later"));
            var options = TestServices.Options(retries: 1);
            options.StatusCodeTranslations = new Dictionary<HttpStatusCode, HttpStatusCode>
            {
                [HttpStatusCode.NotFound] = HttpStatusCode.ServiceUnavailable
            };

            Func<Task> act = () => TestServices.Real(options).SendAsync(TestServices.Get(Url("/flaky")));

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.FailureKind.Should().Be(HttpFailureKind.StatusCode);
            ex.Status.Should().Be(404);
            ex.TranslatedStatus.Should().Be(503);
            ex.IsTransient.Should().BeTrue();
            ex.Response.Should().Be("try later");
            Received("/flaky").Should().HaveCount(2, "the translated 503 is transient, so it is retried once");
        }

        [Fact]
        public async Task A_body_translator_turns_a_success_into_a_failure()
        {
            Server.Given(Request.Create().WithPath("/busy").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(200).WithBody("BUSY"));
            var options = TestServices.Options();
            options.StatusCodeTranslator = (status, body) => body == "BUSY"
                ? HttpStatusCode.ServiceUnavailable
                : (HttpStatusCode?)null;

            Func<Task> act = () => TestServices.Real(options).SendAsync(TestServices.Get(Url("/busy")));

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.Status.Should().Be(200);
            ex.TranslatedStatus.Should().Be(503);
            ex.Response.Should().Be("BUSY");
            ex.IsTransient.Should().BeTrue();
        }

        [Fact]
        public async Task A_redirect_is_not_followed_and_fails_by_default()
        {
            Server.Given(Request.Create().WithPath("/old").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(302).WithHeader("Location", "/new"));

            Func<Task> act = () => TestServices.Real().SendAsync(TestServices.Get(Url("/old")));

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.Status.Should().Be(302);
            ex.IsTransient.Should().BeFalse();
            Received("/new").Should().BeEmpty();
        }

        [Fact]
        public async Task The_redirect_location_is_available_when_redirects_are_expected()
        {
            Server.Given(Request.Create().WithPath("/old").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(302).WithHeader("Location", "/new"));
            var options = TestServices.Options();
            options.ExpectedOkStatusCodes = new[] { HttpStatusCode.OK, HttpStatusCode.Redirect };

            var response = await TestServices.Real(options).SendAsync(TestServices.Get(Url("/old")));

            response.GetRedirectLocation().Should().Be("/new");
        }

        [Fact]
        public async Task NewRequest_sends_browser_like_headers()
        {
            Server.Given(Request.Create().WithPath("/headers").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(200));

            await TestServices.Real().SendAsync(() => Http.NewRequest(HttpMethod.Get, Url("/headers")));

            var headers = Received("/headers").Should().ContainSingle().Which.Headers;
            headers["User-Agent"].Should().Contain("Mozilla/5.0");
            headers["Accept-Encoding"].Should().Contain("gzip").And.Contain("deflate");
            headers["Accept-Language"].Should().Contain("lt");
        }

        [Fact]
        public async Task Cookies_and_custom_headers_are_sent()
        {
            Server.Given(Request.Create().WithPath("/cookies").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(200));

            await TestServices.Real().SendAsync(() => Http.NewRequest(HttpMethod.Get, Url("/cookies"))
                .AddCookies(new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" })
                .AddCustomHeader("X-Api-Key", "k1")
                .AddOriginHeader("https://origin.test"));

            var headers = Received("/cookies").Should().ContainSingle().Which.Headers;
            headers["Cookie"].Should().Be("a=1; b=2");
            headers["X-Api-Key"].Should().Be("k1");
            headers["Origin"].Should().Be("https://origin.test");
        }

        [Fact]
        public async Task Form_content_is_sent_url_encoded()
        {
            Server.Given(Request.Create().WithPath("/form").UsingPost())
                .RespondWith(Response.Create().WithStatusCode(200));

            await TestServices.Real().SendAsync(() => new HttpRequestMessage(HttpMethod.Post, Url("/form"))
            {
                Content = new Dictionary<string, string> { ["name"] = "Jonas", ["city"] = "Vilnius" }
                    .ToFormUrlEncodedContent()
            });

            var request = Received("/form").Should().ContainSingle().Which;
            request.Headers["Content-Type"].Should().StartWith("application/x-www-form-urlencoded");
            System.Text.Encoding.UTF8.GetString(request.Body).Should().Be("name=Jonas&city=Vilnius");
        }

        [Fact]
        public async Task A_custom_reader_gets_the_streamed_response()
        {
            var data = Responses.Pattern(100_000);
            Server.Given(Request.Create().WithPath("/data").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(200)
                    .WithHeader("Content-Type", "application/octet-stream")
                    .WithBody(data));

            var received = await TestServices.Real().SendAsync(TestServices.Get(Url("/data")),
                async (response, ct) =>
                {
                    using (var stream = await response.Content.ReadAsStreamAsync())
                    using (var copy = new MemoryStream())
                    {
                        await stream.CopyToAsync(copy, ct);
                        return copy.ToArray();
                    }
                });

            received.Should().Equal(data);
        }
    }
}
