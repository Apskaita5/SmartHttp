using A5Soft.Http.Diagnostics;
using A5Soft.Http.Diagnostics.Context;
using A5Soft.Http.Logging.Dal.Internal;
using A5Soft.Http.Logging.Dal.Records;
using A5Soft.Http.Logging.Dal.Tests.Infrastructure;
using FluentAssertions;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Xunit;

namespace A5Soft.Http.Logging.Dal.Tests
{
    /// <summary>
    /// The background writer: batching, flushing, failures, a full queue and shutdown, with a fake store.
    /// </summary>
    public sealed class DalHttpLoggerTests
    {
        private static DalHttpLoggerOptions Options(int batchSize = 200, int flushMs = 50, int queueCapacity = 20_000)
        {
            return new DalHttpLoggerOptions
            {
                AgentFactory = month => throw new NotSupportedException("the fake store is used"),
                BatchSize = batchSize,
                FlushInterval = TimeSpan.FromMilliseconds(flushMs),
                QueueCapacity = queueCapacity,
                WriteRetryDelay = TimeSpan.FromMilliseconds(10)
            };
        }

        /// <summary>
        /// Real contexts: the given number of successful operations (one attempt each).
        /// </summary>
        private static async Task<(IReadOnlyList<HttpAttemptContext> Attempts, IReadOnlyList<HttpOperationContext> Operations)>
            ContextsAsync(int operations)
        {
            var source = new LogSource();
            var service = LogSource.CreateService((request, n) => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("ok")
            }, source);
            for (var i = 0; i < operations; i++)
                await LogSource.TrySendAsync(service, () => new HttpRequestMessage(HttpMethod.Get, $"https://api.example.com/items/{i}"));
            return (source.Attempts, source.Operations);
        }

        private static void LogAll(IHttpLogger logger,
            (IReadOnlyList<HttpAttemptContext> Attempts, IReadOnlyList<HttpOperationContext> Operations) contexts)
        {
            for (var i = 0; i < contexts.Attempts.Count; i++)
            {
                logger.LogAttempt(contexts.Attempts[i]);
                logger.LogOperation(contexts.Operations[i]);
            }
        }

        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            var watch = Stopwatch.StartNew();
            while (!condition())
            {
                if (watch.ElapsedMilliseconds > 5000) throw new TimeoutException("The condition was not met within 5 s.");
                await Task.Delay(10);
            }
        }


        [Fact]
        public async Task Entries_are_written_within_the_flush_interval()
        {
            var store = new FakeStore();
            var contexts = await ContextsAsync(3);
            using (var logger = new DalHttpLogger(Options(flushMs: 50), store))
            {
                LogAll(logger, contexts);

                await WaitUntilAsync(() => logger.Written == 6);

                store.Attempts.Should().HaveCount(3);
                store.Operations.Should().HaveCount(3);
                store.Writes.Should().OnlyContain(w => w.Month == HttpLogRecordFactory.MonthOf(DateTimeOffset.UtcNow));
            }
        }

        [Fact]
        public async Task Batches_are_limited_to_the_batch_size()
        {
            var store = new FakeStore();
            var contexts = await ContextsAsync(5);
            var logger = new DalHttpLogger(Options(batchSize: 4, flushMs: 10_000), store);

            LogAll(logger, contexts);
            logger.Dispose();

            store.Writes.Select(w => w.Attempts + w.Operations).Should().OnlyContain(n => n <= 4);
            logger.Written.Should().Be(10);
        }

        [Fact]
        public async Task Dispose_writes_what_is_still_queued()
        {
            var store = new FakeStore();
            var contexts = await ContextsAsync(2);
            var logger = new DalHttpLogger(Options(flushMs: 60_000), store);

            LogAll(logger, contexts);
            logger.Dispose();

            logger.Written.Should().Be(4);
            store.IsDisposed.Should().BeTrue();
        }

        [Fact]
        public async Task A_failed_write_is_retried_on_a_reopened_database()
        {
            var store = new FakeStore { FailuresLeft = 2 };
            var contexts = await ContextsAsync(1);
            var logger = new DalHttpLogger(Options(), store);

            LogAll(logger, contexts);
            logger.Dispose();

            logger.Written.Should().Be(2);
            logger.Failed.Should().Be(0);
            store.Resets.Should().Be(2);
        }

        [Fact]
        public async Task A_batch_that_cannot_be_written_is_dropped_without_breaking_anything()
        {
            var store = new FakeStore { AlwaysFail = true };
            var contexts = await ContextsAsync(2);
            var logger = new DalHttpLogger(Options(), store);

            LogAll(logger, contexts);
            logger.Dispose();

            logger.Written.Should().Be(0);
            logger.Failed.Should().Be(4);
        }

        [Fact]
        public async Task A_full_queue_drops_entries_instead_of_blocking()
        {
            var store = new FakeStore { Gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously) };
            var contexts = await ContextsAsync(5);
            var logger = new DalHttpLogger(Options(batchSize: 1, queueCapacity: 2), store);

            var watch = Stopwatch.StartNew();
            LogAll(logger, contexts);                     // 10 entries; the store is blocked
            watch.ElapsedMilliseconds.Should().BeLessThan(1000, "logging never waits for the store");

            store.Gate.SetResult(true);
            logger.Dispose();

            logger.Dropped.Should().BeGreaterThanOrEqualTo(7);
            (logger.Written + logger.Dropped).Should().Be(10);
        }

        [Fact]
        public async Task Entries_logged_after_dispose_are_dropped()
        {
            var store = new FakeStore();
            var contexts = await ContextsAsync(1);
            var logger = new DalHttpLogger(Options(), store);
            logger.Dispose();

            LogAll(logger, contexts);

            logger.Dropped.Should().Be(2);
            store.Attempts.Should().BeEmpty();
        }

        [Fact]
        public void Invalid_options_are_rejected()
        {
            Action noFactory = () => new DalHttpLogger(new DalHttpLoggerOptions());
            Action noBatch = () => new DalHttpLogger(new DalHttpLoggerOptions { AgentFactory = m => null, BatchSize = 0 });

            noFactory.Should().Throw<ArgumentException>();
            noBatch.Should().Throw<ArgumentException>();
        }

        [Fact]
        public async Task A_composite_logger_takes_the_widest_policy_and_survives_a_failing_logger()
        {
            var first = new LogSource(successDetailSampleRate: 0.02);
            var failing = new FailingLogger();
            var last = new LogSource(successDetailSampleRate: 0.5);
            var composite = new CompositeHttpLogger(first, failing, last);
            var contexts = await ContextsAsync(1);

            LogAll(composite, contexts);

            composite.Policy.SuccessDetailSampleRate.Should().Be(0.5);
            first.Attempts.Should().HaveCount(1);
            last.Attempts.Should().HaveCount(1, "a failing logger doesn't stop the others");
            last.Operations.Should().HaveCount(1);
        }


        private sealed class FakeStore : IHttpLogStore
        {
            public List<(DateTime Month, int Attempts, int Operations)> Writes { get; } =
                new List<(DateTime Month, int Attempts, int Operations)>();

            public List<HttpAttemptRecord> Attempts { get; } = new List<HttpAttemptRecord>();

            public List<HttpOperationRecord> Operations { get; } = new List<HttpOperationRecord>();

            public int FailuresLeft { get; set; }

            public bool AlwaysFail { get; set; }

            public TaskCompletionSource<bool> Gate { get; set; }

            public int Resets { get; private set; }

            public bool IsDisposed { get; private set; }

            public async Task WriteAsync(DateTime month, IReadOnlyList<HttpAttemptRecord> attempts,
                IReadOnlyList<HttpOperationRecord> operations)
            {
                if (null != Gate) await Gate.Task;
                if (AlwaysFail || FailuresLeft-- > 0) throw new IOException("The disk is full.");

                Writes.Add((month, attempts.Count, operations.Count));
                Attempts.AddRange(attempts);
                Operations.AddRange(operations);
            }

            public void Reset(DateTime month) => Resets++;

            public void Dispose() => IsDisposed = true;
        }

        private sealed class FailingLogger : IHttpLogger
        {
            public HttpLogPolicy Policy { get; } = new HttpLogPolicy();

            public void LogAttempt(HttpAttemptContext attempt) => throw new InvalidOperationException("broken");

            public void LogOperation(HttpOperationContext operation) => throw new InvalidOperationException("broken");
        }
    }
}
