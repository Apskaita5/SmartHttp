using A5Soft.Http.Diagnostics.Context;
using A5Soft.Http.Tests.Infrastructure;
using FluentAssertions;
using System;
using System.Diagnostics;
using System.Net.Http;
using System.Threading.Tasks;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using Xunit;

namespace A5Soft.Http.Tests.Retry
{
    /// <summary>
    /// Group 2: retries over a real connection (status codes, Retry-After, rate-limit headers, refused connections).
    /// </summary>
    public sealed class RetryTests : WireMockTestBase
    {
        /// <summary>
        /// Serves the status codes given, one per request, then keeps repeating the last one.
        /// </summary>
        private void ServeSequence(string path, params int[] statuses)
        {
            for (var i = 0; i < statuses.Length; i++)
            {
                var mapping = Server.Given(Request.Create().WithPath(path).UsingAnyMethod()).InScenario(path);
                if (i > 0) mapping = mapping.WhenStateIs($"after {i}");
                if (i < statuses.Length - 1) mapping = mapping.WillSetStateTo($"after {i + 1}");
                mapping.RespondWith(Response.Create().WithStatusCode(statuses[i]).WithBody($"response {i + 1}"));
            }
        }


        [Fact]
        public async Task Transient_failures_are_retried_until_success()
        {
            ServeSequence("/recovering", 503, 502, 200);
            var logger = new RecordingLogger();

            var response = await TestServices.Real(TestServices.Options(retries: 3, logger))
                .SendAsync(TestServices.Get(Url("/recovering")));

            response.Response.Should().Be("response 3");
            Received("/recovering").Should().HaveCount(3);
            logger.Attempts.Should().HaveCount(3);
            logger.Attempts[0].Outcome.Kind.Should().Be(HttpOutcomeKind.StatusCode);
            logger.Attempts[0].Outcome.IsTransient.Should().BeTrue();
            logger.Attempts[0].NextDelay.Should().Be(FastRetryPolicy.Delay);
            logger.Attempts[2].Outcome.IsSuccess.Should().BeTrue();
            logger.Operations.Should().ContainSingle().Which.Succeeded.Should().BeTrue();
        }

        [Fact]
        public async Task A_client_error_is_not_retried()
        {
            ServeSequence("/bad", 400);

            Func<Task> act = () => TestServices.Real(TestServices.Options(retries: 3))
                .SendAsync(TestServices.Get(Url("/bad")));

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.FailureKind.Should().Be(HttpFailureKind.StatusCode);
            ex.Status.Should().Be(400);
            ex.IsTransient.Should().BeFalse();
            ex.RetryAttempts.Should().Be(0);
            ex.RetryNoSoonerThan.Should().BeNull();
            Received("/bad").Should().HaveCount(1);
        }

        [Fact]
        public async Task Retries_stop_at_the_configured_count()
        {
            ServeSequence("/down", 503);

            Func<Task> act = () => TestServices.Real(TestServices.Options(retries: 2))
                .SendAsync(TestServices.Get(Url("/down")));

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.IsTransient.Should().BeTrue();
            ex.RetryAttempts.Should().Be(2);
            ex.Response.Should().Be("response 1");
            Received("/down").Should().HaveCount(3);
        }

        [Fact]
        public async Task A_failed_POST_status_is_retried()
        {
            ServeSequence("/orders", 503, 201);

            var response = await TestServices.Real(TestServices.Options(retries: 1))
                .SendAsync(TestServices.Post(Url("/orders"), "{\"id\":1}"));

            response.StatusCode.Should().Be(201);
            Received("/orders").Should().HaveCount(2);
        }

        [Fact]
        public async Task The_default_policy_waits_for_Retry_After()
        {
            Server.Given(Request.Create().WithPath("/later").UsingGet()).InScenario("later")
                .WillSetStateTo("ready")
                .RespondWith(Response.Create().WithStatusCode(503).WithHeader("Retry-After", "2"));
            Server.Given(Request.Create().WithPath("/later").UsingGet()).InScenario("later")
                .WhenStateIs("ready")
                .RespondWith(Response.Create().WithStatusCode(200).WithBody("done"));
            var options = new HttpRequestOptions { Retries = 1 };      // the real DefaultHttpRetryPolicy
            var watch = Stopwatch.StartNew();

            var response = await TestServices.Real(options).SendAsync(TestServices.Get(Url("/later")));

            response.Response.Should().Be("done");
            watch.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(1.8));
        }

        [Fact]
        public async Task A_Retry_After_longer_than_the_maximum_delay_stops_retrying()
        {
            Server.Given(Request.Create().WithPath("/maintenance").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(503).WithHeader("Retry-After", "120"));
            var options = TestServices.Options(retries: 3);
            options.MaxRetryDelay = TimeSpan.FromSeconds(30);

            Func<Task> act = () => TestServices.Real(options).SendAsync(TestServices.Get(Url("/maintenance")));

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.RetryAttempts.Should().Be(0);
            ex.RetryNoSoonerThan.Should().NotBeNull();
            ex.RetryNoSoonerThan.Value.Should().BeGreaterThan(TimeSpan.FromSeconds(100))
                .And.BeLessThanOrEqualTo(TimeSpan.FromSeconds(120));
            Received("/maintenance").Should().HaveCount(1);
        }

        [Fact]
        public async Task An_exhausted_rate_limit_tells_when_to_call_again()
        {
            Server.Given(Request.Create().WithPath("/limited").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(429)
                    .WithHeader("RateLimit-Remaining", "0")
                    .WithHeader("RateLimit-Reset", "30"));

            Func<Task> act = () => TestServices.Real(TestServices.Options())
                .SendAsync(TestServices.Get(Url("/limited")));

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.Status.Should().Be(429);
            ex.IsTransient.Should().BeTrue();
            ex.RetryNoSoonerThan.Should().NotBeNull();
            ex.RetryNoSoonerThan.Value.Should().BeGreaterThan(TimeSpan.FromSeconds(25))
                .And.BeLessThanOrEqualTo(TimeSpan.FromSeconds(30));
        }

        [Fact]
        public async Task A_refused_connection_is_a_transient_network_failure()
        {
            var url = TestUtil.ClosedPortUrl("/nothing");
            var logger = new RecordingLogger();

            Func<Task> act = () => TestServices.Real(TestServices.Options(retries: 1, logger))
                .SendAsync(TestServices.Get(url));

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.FailureKind.Should().Be(HttpFailureKind.Network);
            ex.IsTransient.Should().BeTrue();
            ex.RetryAttempts.Should().Be(1);
            ex.Status.Should().BeNull();
            ex.InnerException.Should().BeAssignableTo<HttpRequestException>();
            logger.Attempts.Should().HaveCount(2)
                .And.OnlyContain(a => a.Outcome.Kind == HttpOutcomeKind.Network);
        }

        [Fact]
        public async Task The_exception_message_shows_a_limited_part_of_the_error_body()
        {
            Server.Given(Request.Create().WithPath("/verbose").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(500).WithBody(new string('x', 5000)));
            var options = TestServices.Options();
            options.MaxErrorResponseLength = 100;

            Func<Task> act = () => TestServices.Real(options).SendAsync(TestServices.Get(Url("/verbose")));

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.Response.Should().HaveLength(5000, "the full body is kept on the exception");
            ex.Message.Should().Contain("first 100 of 5000 characters")
                .And.NotContain(new string('x', 101));
        }
    }
}
