using A5Soft.Http.Diagnostics.Context;
using A5Soft.Http.Tests.Infrastructure;
using FluentAssertions;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using Xunit;

namespace A5Soft.Http.Tests.Timeouts
{
    /// <summary>
    /// Group 3: timeouts and cancellation of a slow server (a real connection).
    /// </summary>
    public sealed class TimeoutTests : WireMockTestBase
    {
        private void ServeSlowly(string path, TimeSpan delay)
        {
            Server.Given(Request.Create().WithPath(path).UsingGet())
                .RespondWith(Response.Create().WithStatusCode(200).WithBody("late").WithDelay(delay));
        }


        [Fact]
        public async Task The_attempt_timeout_fails_a_slow_attempt()
        {
            ServeSlowly("/slow", TimeSpan.FromSeconds(3));
            var logger = new RecordingLogger();
            var options = TestServices.Options(retries: 0, logger);
            options.AttemptTimeout = TimeSpan.FromMilliseconds(300);
            var watch = Stopwatch.StartNew();

            Func<Task> act = () => TestServices.Real(options).SendAsync(TestServices.Get(Url("/slow")));

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.FailureKind.Should().Be(HttpFailureKind.Timeout);
            ex.IsTransient.Should().BeTrue();
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));
            logger.LastAttempt.Outcome.Kind.Should().Be(HttpOutcomeKind.Timeout);
        }

        [Fact]
        public async Task A_timed_out_attempt_is_retried()
        {
            ServeSlowly("/slow", TimeSpan.FromSeconds(3));
            var logger = new RecordingLogger();
            var options = TestServices.Options(retries: 1, logger);
            options.AttemptTimeout = TimeSpan.FromMilliseconds(200);

            Func<Task> act = () => TestServices.Real(options).SendAsync(TestServices.Get(Url("/slow")));

            // (the server logs a request only when its delayed response is done, so the attempts are counted
            // from the logger)
            (await act.Should().ThrowAsync<HttpException>()).Which.RetryAttempts.Should().Be(1);
            logger.Attempts.Should().HaveCount(2).And.OnlyContain(a => a.Outcome.Kind == HttpOutcomeKind.Timeout);
        }

        [Fact]
        public async Task The_client_timeout_is_a_timeout_failure()
        {
            ServeSlowly("/slow", TimeSpan.FromSeconds(3));

            Func<Task> act = () => TestServices.Real(TestServices.Options(), clientTimeout: TimeSpan.FromMilliseconds(300))
                .SendAsync(TestServices.Get(Url("/slow")));

            (await act.Should().ThrowAsync<HttpException>()).Which.FailureKind.Should().Be(HttpFailureKind.Timeout);
        }

        [Fact]
        public async Task Caller_cancellation_throws_and_is_not_retried()
        {
            ServeSlowly("/slow", TimeSpan.FromSeconds(3));
            var logger = new RecordingLogger();
            using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300)))
            {
                Func<Task> act = () => TestServices.Real(TestServices.Options(retries: 3, logger))
                    .SendAsync(TestServices.Get(Url("/slow")), ct: cts.Token);

                await act.Should().ThrowAsync<OperationCanceledException>();
            }

            logger.Attempts.Should().ContainSingle().Which.Outcome.Kind.Should().Be(HttpOutcomeKind.Cancelled);
            logger.Operations.Should().ContainSingle().Which.Succeeded.Should().BeFalse();
        }

        [Fact]
        public async Task An_already_cancelled_token_sends_nothing()
        {
            Server.Given(Request.Create().WithPath("/slow").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(200));

            Func<Task> act = () => TestServices.Real()
                .SendAsync(TestServices.Get(Url("/slow")), ct: new CancellationToken(true));

            await act.Should().ThrowAsync<OperationCanceledException>();
            Received("/slow").Should().BeEmpty();
        }
    }

    /// <summary>
    /// Group 3: the read idle timeout (headers arrive, the body stalls), with a scripted handler -
    /// a real server cannot pause in the middle of a body on demand.
    /// </summary>
    public sealed class ReadIdleTimeoutTests
    {
        private const string Url = "http://idle.test/file";


        private static HttpRequestOptions IdleOptions(TimeSpan idle, int retries = 0, RecordingLogger logger = null)
        {
            var options = TestServices.Options(retries, logger);
            options.ReadIdleTimeout = idle;
            return options;
        }

        private static async Task<byte[]> ReadAllAsync(System.Net.Http.HttpResponseMessage response,
            CancellationToken ct)
        {
            using (var stream = await response.Content.ReadAsStreamAsync())
            using (var copy = new MemoryStream())
            {
                await stream.CopyToAsync(copy, ct);
                return copy.ToArray();
            }
        }


        [Fact]
        public async Task A_stalled_download_fails_with_a_timeout()
        {
            var handler = new FakeHandler(request =>
                Responses.Stream(ScriptedStream.Stalling(Responses.Pattern(1000))));
            var logger = new RecordingLogger();
            var watch = Stopwatch.StartNew();

            Func<Task> act = () => TestServices.With(handler, IdleOptions(TimeSpan.FromMilliseconds(300), 0, logger))
                .DownloadAsync(TestServices.Get(Url), ct => Task.FromResult<Stream>(new MemoryStream()));

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.FailureKind.Should().Be(HttpFailureKind.Timeout);
            ex.IsTransient.Should().BeTrue();
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3));
            logger.LastAttempt.Outcome.Kind.Should().Be(HttpOutcomeKind.Timeout);
        }

        [Fact]
        public async Task A_stalled_custom_read_fails_with_a_timeout_and_is_retried()
        {
            var handler = new FakeHandler((request, number) => number == 1
                ? Responses.Stream(ScriptedStream.Stalling(Responses.Pattern(100)))
                : Responses.Bytes(Responses.Pattern(100)));

            var data = await TestServices.With(handler, IdleOptions(TimeSpan.FromMilliseconds(300), retries: 1))
                .SendAsync<byte[]>(TestServices.Get(Url), ReadAllAsync);

            data.Should().Equal(Responses.Pattern(100));
            handler.Count.Should().Be(2);
        }

        [Fact]
        public async Task A_slow_but_steady_body_is_not_cut_off()
        {
            // 10 chunks, one every 100 ms: 1 s in total, but never 400 ms without data
            var body = Responses.Pattern(10 * 100);
            var handler = new FakeHandler(request =>
                Responses.Stream(ScriptedStream.Trickle(body, 100, TimeSpan.FromMilliseconds(100))));

            var data = await TestServices.With(handler, IdleOptions(TimeSpan.FromMilliseconds(400)))
                .SendAsync<byte[]>(TestServices.Get(Url), ReadAllAsync);

            data.Should().Equal(body);
        }

        [Fact]
        public async Task Time_spent_by_the_consumer_between_reads_does_not_count()
        {
            var body = Responses.Pattern(3 * 100);
            var handler = new FakeHandler(request => Responses.Stream(new ScriptedStream(body, chunkSize: 100)));

            var data = await TestServices.With(handler, IdleOptions(TimeSpan.FromMilliseconds(200)))
                .SendAsync(TestServices.Get(Url), async (response, ct) =>
                {
                    using (var stream = await response.Content.ReadAsStreamAsync())
                    using (var copy = new MemoryStream())
                    {
                        var buffer = new byte[100];
                        int read;
                        while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
                        {
                            copy.Write(buffer, 0, read);
                            await Task.Delay(400, ct);          // a slow consumer, longer than the idle timeout
                        }
                        return copy.ToArray();
                    }
                });

            data.Should().Equal(body);
        }

        [Fact]
        public async Task A_broken_body_is_a_transient_network_failure()
        {
            var handler = new FakeHandler(request => Responses.Stream(ScriptedStream.Failing(Responses.Pattern(500))));

            Func<Task> act = () => TestServices.With(handler, TestServices.Options())
                .SendAsync<byte[]>(TestServices.Get(Url), ReadAllAsync);

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.FailureKind.Should().Be(HttpFailureKind.Network);
            ex.IsTransient.Should().BeTrue();
        }
    }
}
