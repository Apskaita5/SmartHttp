using A5Soft.Http.Diagnostics;
using A5Soft.Http.Diagnostics.Context;
using A5Soft.Http.Tests.Infrastructure;
using FluentAssertions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Xunit;

namespace A5Soft.Http.Tests.Retry
{
    /// <summary>
    /// Group 2: retry decisions for transport failures, idempotency and custom policies
    /// (scripted handler: the failures are thrown exactly when wanted).
    /// </summary>
    public sealed class RetryLogicTests
    {
        private const string Url = "http://retry.test/items";


        private static FakeHandler FailingFirst(int failures)
        {
            return new FakeHandler((request, number) =>
            {
                if (number <= failures)
                    throw new HttpRequestException("The response ended prematurely.", new IOException("reset"));
                return Responses.Ok($"attempt {number}");
            });
        }


        [Fact]
        public async Task A_network_failure_is_retried()
        {
            var handler = FailingFirst(2);

            var response = await TestServices.With(handler, TestServices.Options(retries: 2))
                .SendAsync(TestServices.Get(Url));

            response.Response.Should().Be("attempt 3");
            handler.Count.Should().Be(3);
        }

        [Fact]
        public async Task A_failed_POST_is_not_resent_when_non_idempotent_retries_are_off()
        {
            var handler = FailingFirst(1);
            var options = TestServices.Options(retries: 2);
            options.RetryNonIdempotentRequests = false;

            Func<Task> act = () => TestServices.With(handler, options).SendAsync(TestServices.Post(Url));

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.FailureKind.Should().Be(HttpFailureKind.Network);
            ex.IsTransient.Should().BeTrue();
            handler.Count.Should().Be(1);
        }

        [Fact]
        public async Task A_failed_POST_is_resent_by_default()
        {
            var handler = FailingFirst(1);

            await TestServices.With(handler, TestServices.Options(retries: 2)).SendAsync(TestServices.Post(Url));

            handler.Count.Should().Be(2);
        }

        [Fact]
        public async Task A_custom_exception_classifier_decides_what_is_transient()
        {
            var handler = FailingFirst(1);
            var options = TestServices.Options(retries: 2);
            options.TransientExceptionClassifier = ex => false;

            Func<Task> act = () => TestServices.With(handler, options).SendAsync(TestServices.Get(Url));

            (await act.Should().ThrowAsync<HttpException>()).Which.IsTransient.Should().BeFalse();
            handler.Count.Should().Be(1);
        }

        [Fact]
        public async Task A_custom_retry_policy_gets_the_failed_attempt_and_decides()
        {
            var handler = new FakeHandler(request => Responses.Status(503, "busy"));
            var policy = new RecordingRetryPolicy(maxRetries: 1);
            var options = TestServices.Options(retries: 5);
            options.RetryPolicy = policy;

            Func<Task> act = () => TestServices.With(handler, options).SendAsync(TestServices.Get(Url));

            (await act.Should().ThrowAsync<HttpException>()).Which.RetryAttempts.Should().Be(1);
            handler.Count.Should().Be(2, "the policy allows one retry although the options allow five");
            policy.Seen.Should().HaveCount(2);
            policy.Seen[0].Attempt.Should().Be(0);
            policy.Seen[0].Outcome.Kind.Should().Be(HttpOutcomeKind.StatusCode);
            policy.Seen[0].Response.StatusCode.Should().Be(503);
            policy.Seen[0].ErrorResponse.Should().Be("busy");
            policy.Seen[0].Url.BaseUrl.Should().Be("http://retry.test");
            policy.Seen[0].Url.Path.Should().Be("/items");
        }

        [Fact]
        public async Task The_request_factory_is_called_for_every_attempt()
        {
            var handler = FailingFirst(2);
            var created = new List<HttpRequestMessage>();

            await TestServices.With(handler, TestServices.Options(retries: 2)).SendAsync(() =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, Url);
                created.Add(request);
                return request;
            });

            created.Should().HaveCount(3).And.OnlyHaveUniqueItems();
        }

        [Fact]
        public async Task A_request_factory_returning_null_is_a_programming_error()
        {
            var handler = new FakeHandler(request => Responses.Ok());

            Func<Task> act = () => TestServices.With(handler).SendAsync(() => null);

            await act.Should().ThrowAsync<InvalidOperationException>();
            handler.Count.Should().Be(0);
        }

        [Fact]
        public void The_retry_count_is_limited()
        {
            new HttpRequestOptions { Retries = 50 }.Retries.Should().Be(HttpRequestOptions.MaxRetries);
            new HttpRequestOptions { Retries = -1 }.Retries.Should().Be(0);
        }

        [Fact]
        public void The_default_backoff_grows_exponentially_with_jitter()
        {
            for (var i = 0; i < 20; i++)
            {
                DefaultHttpRetryPolicy.GetBackoff(1).TotalMilliseconds.Should().BeInRange(800, 1200);
                DefaultHttpRetryPolicy.GetBackoff(2).TotalMilliseconds.Should().BeInRange(1600, 2400);
                DefaultHttpRetryPolicy.GetBackoff(3).TotalMilliseconds.Should().BeInRange(3200, 4800);
            }
        }


        private sealed class RecordingRetryPolicy : IHttpRetryPolicy
        {
            private readonly int _maxRetries;

            public RecordingRetryPolicy(int maxRetries) => _maxRetries = maxRetries;

            public List<HttpAttemptContext> Seen { get; } = new List<HttpAttemptContext>();

            public TimeSpan? GetRetryDelay(HttpAttemptContext failedAttempt)
            {
                Seen.Add(failedAttempt);
                return failedAttempt.Attempt < _maxRetries ? TimeSpan.FromMilliseconds(5) : (TimeSpan?)null;
            }
        }
    }
}
