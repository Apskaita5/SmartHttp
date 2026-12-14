using A5Soft.Http.Diagnostics.Context;
using A5Soft.Http.Diagnostics.Throttling;
using A5Soft.Http.Tests.Infrastructure;
using FluentAssertions;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace A5Soft.Http.Tests.Throttling
{
    /// <summary>
    /// Group 6: the throttle - limits, queue order, rejection, and pauses from server signals.
    /// Timing assertions use generous margins: they check that a wait happened, not its exact length.
    /// </summary>
    public sealed class ThrottleTests
    {
        private const string Host = "http://throttle.test";


        private static FakeHandler Delayed(int delayMs)
        {
            return new FakeHandler(async (request, number, ct) =>
            {
                await Task.Delay(delayMs, ct);
                return Responses.Ok($"response {number}");
            });
        }

        private static HttpRequestOptions Options(TimeSpan? maxThrottleWait = null,
            HttpThrottleRejectMode mode = HttpThrottleRejectMode.WhenCertain,
            HttpRequestPriority priority = HttpRequestPriority.Normal, RecordingLogger logger = null, int retries = 0)
        {
            var options = TestServices.Options(retries, logger);
            options.MaxThrottleWait = maxThrottleWait ?? TimeSpan.FromSeconds(30);
            options.ThrottleRejectMode = mode;
            options.Priority = priority;
            return options;
        }

        private static TimeSpan Gap(FakeHandler handler, int first, int second)
        {
            var requests = handler.Requests;
            return requests[second].ArrivedAt - requests[first].ArrivedAt;
        }


        #region Limits

        [Fact]
        public async Task Max_concurrency_limits_requests_in_flight()
        {
            var handler = Delayed(150);
            var service = TestServices.With(handler, Options(), new[] { new HttpThrottleRule("pair", maxConcurrency: 2) });

            await Task.WhenAll(Enumerable.Range(0, 6).Select(i => service.SendAsync(TestServices.Get($"{Host}/{i}"))));

            handler.MaxInFlight.Should().Be(2);
            handler.Count.Should().Be(6);
        }

        [Fact]
        public async Task The_rate_spaces_requests()
        {
            var handler = Delayed(0);
            var service = TestServices.With(handler, Options(),
                new[] { new HttpThrottleRule("ten-per-second", ratePerSecond: 10, burst: 1) });

            await Task.WhenAll(Enumerable.Range(0, 5).Select(i => service.SendAsync(TestServices.Get($"{Host}/{i}"))));

            Gap(handler, 0, 4).Should().BeGreaterThan(TimeSpan.FromMilliseconds(350), "5 requests at 10/s take 400 ms");
        }

        [Fact]
        public async Task A_burst_goes_at_once()
        {
            var handler = Delayed(0);
            var service = TestServices.With(handler, Options(),
                new[] { new HttpThrottleRule("burst", ratePerSecond: 1, burst: 5) });

            await Task.WhenAll(Enumerable.Range(0, 5).Select(i => service.SendAsync(TestServices.Get($"{Host}/{i}"))));

            Gap(handler, 0, 4).Should().BeLessThan(TimeSpan.FromMilliseconds(500));
        }

        [Fact]
        public async Task The_minimum_interval_spaces_requests()
        {
            var handler = Delayed(0);
            var service = TestServices.With(handler, Options(),
                new[] { new HttpThrottleRule("spaced", minInterval: TimeSpan.FromMilliseconds(200)) });

            await Task.WhenAll(Enumerable.Range(0, 3).Select(i => service.SendAsync(TestServices.Get($"{Host}/{i}"))));

            Gap(handler, 0, 1).Should().BeGreaterThan(TimeSpan.FromMilliseconds(180));
            Gap(handler, 1, 2).Should().BeGreaterThan(TimeSpan.FromMilliseconds(180));
        }

        [Fact]
        public async Task A_rule_for_one_host_does_not_limit_another()
        {
            var tracker = new ConcurrencyTracker();
            var handler = new FakeHandler(async (request, number, ct) =>
            {
                using (tracker.Enter(request.RequestUri.Host))
                {
                    await Task.Delay(150, ct);
                    return Responses.Ok();
                }
            });
            var service = TestServices.With(handler, Options(),
                new[] { new HttpThrottleRule("single", baseUrl: "http://limited.test", maxConcurrency: 1) });

            await Task.WhenAll(Enumerable.Range(0, 3)
                .SelectMany(i => new[] { $"http://limited.test/{i}", $"http://free.test/{i}" })
                .Select(url => service.SendAsync(TestServices.Get(url))));

            tracker.Max("limited.test").Should().Be(1);
            tracker.Max("free.test").Should().Be(3);
        }

        [Fact]
        public async Task An_endpoint_rule_limits_only_its_path_template()
        {
            var tracker = new ConcurrencyTracker();
            var handler = new FakeHandler(async (request, number, ct) =>
            {
                using (tracker.Enter(request.RequestUri.AbsolutePath.StartsWith("/items/") ? "items" : "other"))
                {
                    await Task.Delay(150, ct);
                    return Responses.Ok();
                }
            });
            var service = TestServices.With(handler, Options(), new[]
            {
                new HttpThrottleRule("items", baseUrl: Host, pathTemplate: "/items/{id}", maxConcurrency: 1)
            });

            await Task.WhenAll(new[] { "/items/1", "/items/2", "/items/3", "/other/a", "/other/b" }
                .Select(path => service.SendAsync(TestServices.Get(Host + path))));

            tracker.Max("items").Should().Be(1, "/items/1, /items/2 and /items/3 share the template /items/{id}");
            tracker.Max("other").Should().Be(2);
        }

        #endregion

        #region Queue

        [Fact]
        public async Task Queued_requests_go_by_priority_then_arrival()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var order = new ConcurrentQueue<string>();
            var handler = new FakeHandler(async (request, number, ct) =>
            {
                order.Enqueue(request.RequestUri.AbsolutePath);
                if (request.RequestUri.AbsolutePath == "/first") await gate.Task;
                return Responses.Ok();
            });
            var service = TestServices.With(handler, Options(), new[] { new HttpThrottleRule("one", maxConcurrency: 1) });

            var first = service.SendAsync(TestServices.Get(Host + "/first"));
            await TestUtil.WaitUntilAsync(() => order.Count == 1);

            // queued while the only slot is taken (SendAsync enqueues before it returns)
            var queued = new[]
            {
                service.SendAsync(TestServices.Get(Host + "/background-1"), Options(priority: HttpRequestPriority.Background)),
                service.SendAsync(TestServices.Get(Host + "/normal-1"), Options()),
                service.SendAsync(TestServices.Get(Host + "/interactive"), Options(priority: HttpRequestPriority.Interactive)),
                service.SendAsync(TestServices.Get(Host + "/normal-2"), Options()),
                service.SendAsync(TestServices.Get(Host + "/background-2"), Options(priority: HttpRequestPriority.Background))
            };
            gate.SetResult(true);
            await Task.WhenAll(queued.Append(first));

            order.Should().Equal("/first", "/interactive", "/normal-1", "/normal-2", "/background-1", "/background-2");
        }

        [Fact]
        public async Task A_request_cancelled_in_the_queue_leaves_and_the_queue_goes_on()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var handler = new FakeHandler(async (request, number, ct) =>
            {
                if (request.RequestUri.AbsolutePath == "/first") await gate.Task;
                return Responses.Ok();
            });
            var service = TestServices.With(handler, Options(), new[] { new HttpThrottleRule("one", maxConcurrency: 1) });

            var first = service.SendAsync(TestServices.Get(Host + "/first"));
            await TestUtil.WaitUntilAsync(() => handler.Count == 1);
            using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100)))
            {
                Func<Task> cancelled = () => service.SendAsync(TestServices.Get(Host + "/cancelled"), ct: cts.Token);
                await cancelled.Should().ThrowAsync<OperationCanceledException>();
            }
            var third = service.SendAsync(TestServices.Get(Host + "/third"));
            gate.SetResult(true);
            await Task.WhenAll(first, third);

            handler.Requests.Select(r => r.Path).Should().Equal("/first", "/third");
        }

        [Fact]
        public async Task The_throttle_wait_is_recorded_on_the_attempt()
        {
            var logger = new RecordingLogger();
            var service = TestServices.With(Delayed(0), Options(logger: logger),
                new[] { new HttpThrottleRule("spaced", minInterval: TimeSpan.FromMilliseconds(300)) });

            await Task.WhenAll(service.SendAsync(TestServices.Get(Host + "/1")), service.SendAsync(TestServices.Get(Host + "/2")));

            var waited = logger.Attempts.OrderBy(a => a.ThrottleWait).Last();
            waited.ThrottleWait.Should().BeGreaterThan(TimeSpan.FromMilliseconds(200));
            waited.ThrottleKey.Should().Be(Host);
            waited.ThrottleRuleId.Should().Be("spaced");
            waited.ThrottleState.Should().NotBeNull();
        }

        #endregion

        #region Rejection

        [Fact]
        public async Task A_request_that_certainly_cannot_make_it_is_rejected_at_once()
        {
            var handler = Delayed(0);
            var service = TestServices.With(handler, Options(TimeSpan.FromMilliseconds(200), retries: 3),
                new[] { new HttpThrottleRule("slow", minInterval: TimeSpan.FromSeconds(1)) });
            await service.SendAsync(TestServices.Get(Host + "/1"));
            var watch = Stopwatch.StartNew();

            Func<Task> act = () => service.SendAsync(TestServices.Get(Host + "/2"));

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.FailureKind.Should().Be(HttpFailureKind.Throttled);
            ex.IsTransient.Should().BeTrue();
            ex.RetryAttempts.Should().Be(0, "a throttle rejection is not retried");
            ex.RetryNoSoonerThan.Should().NotBeNull();
            ex.RetryNoSoonerThan.Value.Should().BeGreaterThan(TimeSpan.FromMilliseconds(500));
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(500));
            handler.Count.Should().Be(1);
        }

        [Fact]
        public async Task Without_a_maximum_wait_a_request_waits_as_long_as_needed()
        {
            var handler = Delayed(0);
            var options = Options();
            options.MaxThrottleWait = null;
            var service = TestServices.With(handler, options,
                new[] { new HttpThrottleRule("slow", minInterval: TimeSpan.FromMilliseconds(600)) });

            await service.SendAsync(TestServices.Get(Host + "/1"));
            await service.SendAsync(TestServices.Get(Host + "/2"));

            Gap(handler, 0, 1).Should().BeGreaterThan(TimeSpan.FromMilliseconds(500));
        }

        [Fact]
        public async Task WhenLikely_rejects_on_the_expected_wait_and_WhenCertain_waits()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var handler = new FakeHandler(async (request, number, ct) =>
            {
                if (request.RequestUri.AbsolutePath == "/slow") await Task.Delay(300, ct);
                if (request.RequestUri.AbsolutePath == "/hold") await gate.Task;
                return Responses.Ok();
            });
            var service = TestServices.With(handler, Options(), new[] { new HttpThrottleRule("one", maxConcurrency: 1) });
            await service.SendAsync(TestServices.Get(Host + "/slow"));    // the key learns: a request takes ~300 ms

            var hold = service.SendAsync(TestServices.Get(Host + "/hold"));
            await TestUtil.WaitUntilAsync(() => handler.Count == 2);

            var logger = new RecordingLogger();
            Func<Task> likely = () => service.SendAsync(TestServices.Get(Host + "/likely"),
                Options(TimeSpan.FromMilliseconds(100), HttpThrottleRejectMode.WhenLikely, logger: logger));
            (await likely.Should().ThrowAsync<HttpException>()).Which.FailureKind.Should().Be(HttpFailureKind.Throttled);
            logger.LastAttempt.ThrottleEstimate.Expected.Should().NotBeNull();
            logger.LastAttempt.ThrottleEstimate.Expected.Value.Should().BeGreaterThan(TimeSpan.FromMilliseconds(100));

            var certain = service.SendAsync(TestServices.Get(Host + "/certain"),
                Options(TimeSpan.FromSeconds(5), HttpThrottleRejectMode.WhenCertain));
            gate.SetResult(true);
            await Task.WhenAll(hold, certain);

            handler.Requests.Select(r => r.Path).Should().Equal("/slow", "/hold", "/certain");
        }

        #endregion

        #region Server signals

        [Fact]
        public async Task A_429_with_Retry_After_pauses_the_host()
        {
            var handler = new FakeHandler((request, number) => number == 1
                ? Responses.Status(429).WithRetryAfter(TimeSpan.FromSeconds(1))
                : Responses.Ok());
            var service = TestServices.With(handler, Options());

            Func<Task> act = () => service.SendAsync(TestServices.Get(Host + "/1"));
            (await act.Should().ThrowAsync<HttpException>()).Which.RetryNoSoonerThan.Should().NotBeNull();
            await service.SendAsync(TestServices.Get(Host + "/2"));

            Gap(handler, 0, 1).Should().BeGreaterThan(TimeSpan.FromMilliseconds(850));
        }

        [Fact]
        public async Task An_exhausted_rate_limit_pauses_the_host_until_the_reset()
        {
            var handler = new FakeHandler((request, number) => number == 1
                ? Responses.Ok().WithHeader("X-RateLimit-Remaining", "0").WithHeader("X-RateLimit-Reset", "1")
                : Responses.Ok());
            var service = TestServices.With(handler, Options());

            await service.SendAsync(TestServices.Get(Host + "/1"));
            await service.SendAsync(TestServices.Get(Host + "/2"));

            Gap(handler, 0, 1).Should().BeGreaterThan(TimeSpan.FromMilliseconds(800));
        }

        [Fact]
        public async Task A_429_without_instructions_pauses_for_the_cooldown()
        {
            var handler = new FakeHandler((request, number) => number == 1 ? Responses.Status(429) : Responses.Ok());
            var service = TestServices.With(handler, Options());

            Func<Task> act = () => service.SendAsync(TestServices.Get(Host + "/1"));
            await act.Should().ThrowAsync<HttpException>();
            await service.SendAsync(TestServices.Get(Host + "/2"));

            Gap(handler, 0, 1).Should().BeGreaterThan(TimeSpan.FromMilliseconds(850), "the default cooldown is 1 s");
        }

        [Fact]
        public async Task A_zero_cooldown_turns_the_429_pause_off()
        {
            var handler = new FakeHandler((request, number) => number == 1 ? Responses.Status(429) : Responses.Ok());
            var service = TestServices.With(handler, Options(),
                new[] { new HttpThrottleRule("no-cooldown", baseUrl: Host, throttlingCooldown: TimeSpan.Zero) });

            Func<Task> act = () => service.SendAsync(TestServices.Get(Host + "/1"));
            await act.Should().ThrowAsync<HttpException>();
            await service.SendAsync(TestServices.Get(Host + "/2"));

            Gap(handler, 0, 1).Should().BeLessThan(TimeSpan.FromMilliseconds(500));
        }

        [Fact]
        public async Task A_503_pauses_only_when_it_carries_Retry_After()
        {
            var handler = new FakeHandler((request, number) =>
            {
                switch (number)
                {
                    case 1: return Responses.Status(503);                                          // no instructions
                    case 3: return Responses.Status(503).WithRetryAfter(TimeSpan.FromSeconds(1));  // instructions
                    default: return Responses.Ok();
                }
            });
            var service = TestServices.With(handler, Options());

            for (var i = 1; i <= 4; i++)
            {
                try
                {
                    await service.SendAsync(TestServices.Get($"{Host}/{i}"));
                }
                catch (HttpException)
                {
                    // expected for 1 and 3
                }
            }

            Gap(handler, 0, 1).Should().BeLessThan(TimeSpan.FromMilliseconds(500));
            Gap(handler, 2, 3).Should().BeGreaterThan(TimeSpan.FromMilliseconds(850));
        }

        [Fact]
        public async Task A_custom_advisor_applies_to_its_host_only()
        {
            var advisor = new PausingAdvisor(TimeSpan.FromMilliseconds(500));
            var handler = Delayed(0);
            var service = TestServices.With(handler, Options(), advisors: new Dictionary<string, IHttpThrottleAdvisor>
            {
                ["http://slow.test"] = advisor
            });

            await service.SendAsync(TestServices.Get("http://slow.test/1"));
            await service.SendAsync(TestServices.Get("http://slow.test/2"));
            await service.SendAsync(TestServices.Get("http://fast.test/1"));
            await service.SendAsync(TestServices.Get("http://fast.test/2"));

            Gap(handler, 0, 1).Should().BeGreaterThan(TimeSpan.FromMilliseconds(400));
            Gap(handler, 2, 3).Should().BeLessThan(TimeSpan.FromMilliseconds(300));
            advisor.Seen.Should().HaveCount(2).And.OnlyContain(s => s.Key == "http://slow.test" && s.Rule.Id == "default");
        }

        #endregion


        private sealed class PausingAdvisor : IHttpThrottleAdvisor
        {
            private readonly TimeSpan _pause;

            public PausingAdvisor(TimeSpan pause) => _pause = pause;

            public ConcurrentQueue<HttpThrottleSnapshot> Seen { get; } = new ConcurrentQueue<HttpThrottleSnapshot>();

            public HttpThrottleAdvice Advise(HttpAttemptContext attempt, HttpThrottleSnapshot keyState)
            {
                Seen.Enqueue(keyState);
                return attempt.Outcome.IsSuccess ? new HttpThrottleAdvice(pauseFor: _pause) : HttpThrottleAdvice.None;
            }
        }
    }
}
