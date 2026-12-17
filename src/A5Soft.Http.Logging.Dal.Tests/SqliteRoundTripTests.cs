using A5Soft.DAL.Core;
using A5Soft.DAL.SQLite;
using A5Soft.Http.Logging.Dal.Internal;
using A5Soft.Http.Logging.Dal.Maps;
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
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Xunit;

namespace A5Soft.Http.Logging.Dal.Tests
{
    /// <summary>
    /// End to end through A5Soft.DAL.SQLite: real files, one per month.
    /// </summary>
    public sealed class SqliteRoundTripTests : IDisposable
    {
        private const string ConnectionOptions = "Journal Mode=Wal;Synchronous=Normal;";

        private readonly string _folder = Path.Combine(Path.GetTempPath(), "A5Soft.Http.Logging.Dal.Tests",
            Guid.NewGuid().ToString("N"));


        public SqliteRoundTripTests()
        {
            Directory.CreateDirectory(_folder);
        }


        private ISqlAgent CreateAgent(DateTime month)
        {
            return new SqliteAgent(ConnectionOptions, DalHttpLoggerOptions.MonthlyFilePath(_folder, month), null);
        }

        private DalHttpLoggerOptions Options(double successDetailSampleRate = 0)
        {
            return new DalHttpLoggerOptions
            {
                AgentFactory = CreateAgent,
                FlushInterval = TimeSpan.FromMilliseconds(50),
                WriteRetryDelay = TimeSpan.FromMilliseconds(20),
                Policy = new A5Soft.Http.Diagnostics.HttpLogPolicy { SuccessDetailSampleRate = successDetailSampleRate }
            };
        }

        private async Task<(List<HttpAttemptRecord> Attempts, List<HttpOperationRecord> Operations)> ReadAsync(DateTime month)
        {
            using (var agent = CreateAgent(month))
            {
                var orm = agent.GetDefaultOrmService(new Dictionary<Type, Type>
                {
                    [typeof(HttpAttemptRecord)] = typeof(HttpAttemptRecordMap),
                    [typeof(HttpOperationRecord)] = typeof(HttpOperationRecordMap)
                }, null);
                return (await orm.FetchAllEntitiesAsync<HttpAttemptRecord>(),
                    await orm.FetchAllEntitiesAsync<HttpOperationRecord>());
            }
        }

        private static HttpResponseMessage Text(HttpStatusCode status, string body)
        {
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }

        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            var watch = Stopwatch.StartNew();
            while (!condition())
            {
                if (watch.ElapsedMilliseconds > 10_000) throw new TimeoutException("The condition was not met within 10 s.");
                await Task.Delay(20);
            }
        }

        private static void DeleteDatabase(string file)
        {
            foreach (var path in new[] { file, file + "-wal", file + "-shm" })
                if (File.Exists(path)) File.Delete(path);
        }


        [Fact]
        public async Task Requests_are_stored_in_the_current_month_file()
        {
            var logger = new DalHttpLogger(Options());
            var service = LogSource.CreateService((request, n) => request.RequestUri.AbsolutePath == "/fail"
                ? Text(HttpStatusCode.InternalServerError, "server exploded")
                : Text(HttpStatusCode.OK, "ok"), logger, retries: 1);

            await LogSource.TrySendAsync(service, () => new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/orders/12"));
            await LogSource.TrySendAsync(service, () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/fail?token=abc");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "BEARER-TOKEN");
                return request;
            });
            logger.Dispose();

            var month = HttpLogRecordFactory.MonthOf(DateTimeOffset.UtcNow);
            File.Exists(DalHttpLoggerOptions.MonthlyFilePath(_folder, month)).Should().BeTrue();
            var (attempts, operations) = await ReadAsync(month);

            logger.Written.Should().Be(5);
            attempts.Should().HaveCount(3);                 // 1 success + a failure retried once
            operations.Should().HaveCount(2);
            attempts.Should().OnlyContain(a => a.Id > 0 && a.Host == "https://api.example.com");

            var success = attempts.Single(a => a.Path == "/orders/12");
            success.Endpoint.Should().Be("/orders/{id}");
            success.Outcome.Should().Be("Success");
            success.Status.Should().Be(200);
            success.DetailsJson.Should().BeNull();
            success.ErrorType.Should().BeNull("missing text is stored as NULL, not as an empty string");
            success.StartedUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
            success.StartedUtc.TimeOfDay.Should().NotBe(TimeSpan.Zero, "the time is kept, not only the date");
            success.DurationMs.Should().NotBeNull();

            var failures = attempts.Where(a => a.Path == "/fail").OrderBy(a => a.Attempt).ToList();
            failures.Select(f => f.Outcome).Should().Equal("StatusCode", "StatusCode");
            failures[0].NextDelayMs.Should().NotBeNull();
            failures[1].NextDelayMs.Should().BeNull();
            failures[0].IsTransient.Should().BeTrue();
            failures[0].DetailsJson.Should().Contain("server exploded").And.NotContain("BEARER-TOKEN").And.NotContain("abc");

            var failedOperation = operations.Single(o => o.OperationId == failures[0].OperationId);
            failedOperation.Succeeded.Should().BeFalse();
            failedOperation.Attempts.Should().Be(2);
            failedOperation.FinalStatus.Should().Be(500);
        }

        [Fact]
        public async Task Each_month_gets_its_own_file_and_old_months_are_released()
        {
            var store = new DalHttpLogStore(CreateAgent);
            var months = new[] { new DateTime(2026, 1, 1), new DateTime(2026, 2, 1), new DateTime(2026, 3, 1) };

            foreach (var month in months)
            {
                await store.WriteAsync(month,
                    new[] { new HttpAttemptRecord
                    {
                        OperationId = Guid.NewGuid(), Leg = "Single", Method = "GET", Priority = "Normal",
                        Host = "https://api.example.com", Endpoint = "/", Path = "/", Outcome = "Success",
                        StartedUtc = month.AddHours(12)
                    } },
                    Array.Empty<HttpOperationRecord>());
            }

            foreach (var month in months)
                File.Exists(DalHttpLoggerOptions.MonthlyFilePath(_folder, month)).Should().BeTrue();

            // January is no longer open (only the two newest months are): it can be deleted while logging goes on
            Action deleteJanuary = () => DeleteDatabase(DalHttpLoggerOptions.MonthlyFilePath(_folder, months[0]));
            deleteJanuary.Should().NotThrow();

            (await ReadAsync(months[1])).Attempts.Should().ContainSingle()
                .Which.StartedUtc.Should().Be(months[1].AddHours(12));
            store.Dispose();
        }

        [Fact]
        public async Task A_month_file_deleted_while_logging_is_created_again()
        {
            var logger = new DalHttpLogger(Options());
            var service = LogSource.CreateService((request, n) => Text(HttpStatusCode.OK, "ok"), logger);
            var month = HttpLogRecordFactory.MonthOf(DateTimeOffset.UtcNow);
            var file = DalHttpLoggerOptions.MonthlyFilePath(_folder, month);

            await LogSource.TrySendAsync(service, () => new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/before"));
            await WaitUntilAsync(() => logger.Written == 2);
            DeleteDatabase(file);

            await LogSource.TrySendAsync(service, () => new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/after"));
            logger.Dispose();

            logger.Failed.Should().Be(0);
            (await ReadAsync(month)).Attempts.Should().ContainSingle().Which.Path.Should().Be("/after");
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_folder, recursive: true);
            }
            catch (Exception)
            {
                // best effort
            }
        }
    }
}
