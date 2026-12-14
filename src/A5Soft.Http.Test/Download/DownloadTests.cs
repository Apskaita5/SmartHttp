using A5Soft.Http.Diagnostics.Context;
using A5Soft.Http.Tests.Infrastructure;
using FluentAssertions;
using System;
using System.IO;
using System.Threading.Tasks;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using Xunit;

namespace A5Soft.Http.Tests.Download
{
    /// <summary>
    /// Group 4: downloads over a real connection.
    /// </summary>
    public sealed class DownloadTests : WireMockTestBase
    {
        private readonly TempDirectory _directory = new TempDirectory();


        private void ServeFile(string path, byte[] data)
        {
            Server.Given(Request.Create().WithPath(path).UsingGet())
                .RespondWith(Response.Create().WithStatusCode(200)
                    .WithHeader("Content-Type", "application/octet-stream")
                    .WithBody(data));
        }


        [Fact]
        public async Task A_download_is_written_to_the_target_stream()
        {
            var data = Responses.Pattern(300_000);
            ServeFile("/file.bin", data);
            var target = new MemoryStream();

            await TestServices.Real().DownloadAsync(TestServices.Get(Url("/file.bin")),
                ct => Task.FromResult<Stream>(target));

            target.ToArray().Should().Equal(data);
        }

        [Fact]
        public async Task A_download_to_file_leaves_the_complete_file_only()
        {
            var data = Responses.Pattern(300_000);
            ServeFile("/file.bin", data);
            var path = _directory.File("file.bin");

            await TestServices.Real().DownloadToFileAsync(TestServices.Get(Url("/file.bin")), path);

            File.ReadAllBytes(path).Should().Equal(data);
            File.Exists(path + ".partial").Should().BeFalse();
        }

        [Fact]
        public async Task A_download_to_file_replaces_an_existing_file()
        {
            var data = Responses.Pattern(1000);
            ServeFile("/file.bin", data);
            var path = _directory.File("file.bin");
            File.WriteAllText(path, "old content");

            await TestServices.Real().DownloadToFileAsync(TestServices.Get(Url("/file.bin")), path);

            File.ReadAllBytes(path).Should().Equal(data);
        }

        [Fact]
        public async Task A_failed_download_opens_no_target_and_keeps_the_existing_file()
        {
            Server.Given(Request.Create().WithPath("/missing.bin").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(404).WithBody("no such file"));
            var path = _directory.File("missing.bin");
            File.WriteAllText(path, "old content");

            Func<Task> act = () => TestServices.Real().DownloadToFileAsync(TestServices.Get(Url("/missing.bin")), path);

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.Status.Should().Be(404);
            ex.Response.Should().Be("no such file");
            File.ReadAllText(path).Should().Be("old content");
            File.Exists(path + ".partial").Should().BeFalse();
        }

        public override void Dispose()
        {
            base.Dispose();
            _directory.Dispose();
        }
    }

    /// <summary>
    /// Group 4: download failures that need a scripted body (breaks off) or a failing target.
    /// </summary>
    public sealed class DownloadFailureTests : IDisposable
    {
        private const string Url = "http://download.test/file.bin";
        private readonly TempDirectory _directory = new TempDirectory();


        [Fact]
        public async Task A_broken_download_leaves_no_partial_file()
        {
            var handler = new FakeHandler(request => Responses.Stream(ScriptedStream.Failing(Responses.Pattern(5000))));
            var path = _directory.File("broken.bin");
            File.WriteAllText(path, "old content");

            Func<Task> act = () => TestServices.With(handler).DownloadToFileAsync(TestServices.Get(Url), path);

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.FailureKind.Should().Be(HttpFailureKind.Network);
            File.ReadAllText(path).Should().Be("old content");
            File.Exists(path + ".partial").Should().BeFalse();
        }

        [Fact]
        public async Task A_broken_download_is_retried_into_a_fresh_file()
        {
            var data = Responses.Pattern(5000);
            var handler = new FakeHandler((request, number) => number == 1
                ? Responses.Stream(ScriptedStream.Failing(Responses.Pattern(3000)))
                : Responses.Bytes(data));
            var path = _directory.File("retried.bin");

            await TestServices.With(handler, TestServices.Options(retries: 1)).DownloadToFileAsync(TestServices.Get(Url), path);

            File.ReadAllBytes(path).Should().Equal(data);
            handler.Count.Should().Be(2);
        }

        [Fact]
        public async Task A_target_that_cannot_be_opened_is_a_target_failure_and_is_not_retried()
        {
            var handler = new FakeHandler(request => Responses.Bytes(Responses.Pattern(100)));
            var logger = new RecordingLogger();

            Func<Task> act = () => TestServices.With(handler, TestServices.Options(retries: 3, logger))
                .DownloadAsync(TestServices.Get(Url),
                    ct => throw new UnauthorizedAccessException("Access to the path is denied."));

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.FailureKind.Should().Be(HttpFailureKind.Target);
            ex.IsTransient.Should().BeFalse();
            ex.InnerException.Should().BeOfType<UnauthorizedAccessException>();
            handler.Count.Should().Be(1);
            logger.LastAttempt.Outcome.Kind.Should().Be(HttpOutcomeKind.Target);
        }

        [Fact]
        public async Task A_target_write_error_is_a_target_failure()
        {
            var handler = new FakeHandler(request => Responses.Bytes(Responses.Pattern(100)));

            Func<Task> act = () => TestServices.With(handler, TestServices.Options(retries: 3))
                .DownloadAsync(TestServices.Get(Url), ct => Task.FromResult<Stream>(new FailingWriteStream()));

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.FailureKind.Should().Be(HttpFailureKind.Target);
            ex.InnerException.Should().BeOfType<IOException>();
            handler.Count.Should().Be(1);
        }

        [Fact]
        public async Task A_target_factory_returning_null_is_a_programming_error()
        {
            var handler = new FakeHandler(request => Responses.Bytes(Responses.Pattern(100)));

            Func<Task> act = () => TestServices.With(handler)
                .DownloadAsync(TestServices.Get(Url), ct => Task.FromResult<Stream>(null));

            await act.Should().ThrowAsync<InvalidOperationException>();
        }

        public void Dispose() => _directory.Dispose();
    }
}
