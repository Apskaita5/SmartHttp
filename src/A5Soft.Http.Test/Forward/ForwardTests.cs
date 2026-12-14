using A5Soft.Http.Diagnostics.Context;
using A5Soft.Http.Tests.Infrastructure;
using FluentAssertions;
using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Xunit;

namespace A5Soft.Http.Tests.Forward
{
    /// <summary>
    /// Group 5: file forwarding - what is uploaded, MIME checks, lengths, and which leg a failure belongs to.
    /// </summary>
    public sealed class ForwardTests
    {
        private static readonly byte[] Data = Responses.Pattern(50_000);


        private static HttpResponseMessage Pdf(string fileName = null)
        {
            var response = Responses.Bytes(Data, "application/pdf");
            if (null != fileName)
                response.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
                {
                    FileName = fileName
                };
            return response;
        }

        private static Task ForwardAsync(ForwardServer server, ForwardFileSettings settings,
            IHttpRequestOptions serviceOptions = null, Func<HttpRequestMessage> upload = null)
        {
            return TestServices.With(server.Handler, serviceOptions)
                .ForwardFileAsync(ForwardServer.Download(), upload ?? ForwardServer.Upload(), settings);
        }


        [Fact]
        public async Task A_raw_upload_carries_the_downloaded_bytes_type_and_length()
        {
            var server = new ForwardServer(n => Pdf());

            await ForwardAsync(server, new ForwardFileSettings("application/pdf"));

            var upload = server.Uploads.Should().ContainSingle().Which;
            upload.Body.Should().Equal(Data);
            upload.ContentType.Should().Be("application/pdf");
            upload.ContentLength.Should().Be(Data.Length);
        }

        [Fact]
        public async Task A_multipart_upload_uses_the_field_name_and_the_downloaded_file_name()
        {
            var server = new ForwardServer(n => Pdf("annual report.pdf"));
            var settings = new ForwardFileSettings("application/pdf")
            {
                UploadMode = UploadMode.Multipart,
                MultipartFieldName = "document"
            };

            await ForwardAsync(server, settings);

            var part = server.Uploads.Should().ContainSingle().Which.Part("document");
            part.FileName.Should().Be("annual report.pdf");
            part.ContentType.Should().Be("application/pdf");
            part.Data.Should().Equal(Data);
        }

        [Fact]
        public async Task Without_Content_Disposition_the_file_name_comes_from_the_URL()
        {
            var server = new ForwardServer(n => Pdf());
            var settings = new ForwardFileSettings("application/pdf") { UploadMode = UploadMode.Multipart };

            await TestServices.With(server.Handler).ForwardFileAsync(
                ForwardServer.Download("http://source.test/files/final%20version.pdf"), ForwardServer.Upload(), settings);

            server.Uploads.Single().Part("file").FileName.Should().Be("final version.pdf");
        }

        [Fact]
        public async Task An_explicit_multipart_file_name_wins()
        {
            var server = new ForwardServer(n => Pdf("server name.pdf"));
            var settings = new ForwardFileSettings("application/pdf")
            {
                UploadMode = UploadMode.Multipart,
                MultipartFileName = "chosen.pdf"
            };

            await ForwardAsync(server, settings);

            server.Uploads.Single().Part("file").FileName.Should().Be("chosen.pdf");
        }

        [Fact]
        public async Task The_file_is_added_to_existing_multipart_fields()
        {
            var server = new ForwardServer(n => Pdf("a.pdf"));
            var settings = new ForwardFileSettings("application/pdf") { UploadMode = UploadMode.Multipart };

            await ForwardAsync(server, settings, upload: () => new HttpRequestMessage(HttpMethod.Post, ForwardServer.UploadUrl)
            {
                Content = new MultipartFormDataContent { { new StringContent("42"), "folderId" } }
            });

            var upload = server.Uploads.Single();
            upload.Parts.Select(p => p.Name).Should().Equal("folderId", "file");
            System.Text.Encoding.UTF8.GetString(upload.Part("folderId").Data).Should().Be("42");
        }

        [Fact]
        public async Task A_raw_upload_request_must_have_no_content()
        {
            var server = new ForwardServer(n => Pdf());

            Func<Task> act = () => ForwardAsync(server, new ForwardFileSettings("application/pdf"),
                upload: () => new HttpRequestMessage(HttpMethod.Post, ForwardServer.UploadUrl)
                {
                    Content = new StringContent("not allowed")
                });

            await act.Should().ThrowAsync<InvalidOperationException>();
            server.UploadCount.Should().Be(0);
        }

        [Theory]
        [InlineData("image/*", "image/png", true)]
        [InlineData("", "application/zip", true)]
        [InlineData("*/*", "application/zip", true)]
        [InlineData("APPLICATION/PDF", "application/pdf; charset=binary", true)]
        [InlineData("application/pdf,image/png", "image/png", true)]
        [InlineData("application/pdf", "image/png", false)]
        [InlineData("image/*", "application/pdf", false)]
        public async Task The_downloaded_MIME_type_is_checked(string allowed, string contentType, bool accepted)
        {
            var server = new ForwardServer(n => Responses.Bytes(Data, contentType));
            var settings = new ForwardFileSettings(allowed.Split(',', StringSplitOptions.RemoveEmptyEntries));

            Func<Task> act = () => ForwardAsync(server, settings);

            if (accepted)
            {
                await act.Should().NotThrowAsync();
                server.Uploads.Single().ContentType.Should().Be(MediaTypeHeaderValue.Parse(contentType).MediaType);
            }
            else
            {
                (await act.Should().ThrowAsync<HttpException>()).Which.FailureKind.Should().Be(HttpFailureKind.ContentType);
                server.UploadCount.Should().Be(0);
            }
        }

        [Fact]
        public async Task A_rejected_text_response_is_reported_and_not_retried()
        {
            var server = new ForwardServer(n => Responses.Text(System.Net.HttpStatusCode.OK,
                "<html>Please log in</html>", "text/html; charset=utf-8"));

            Func<Task> act = () => ForwardAsync(server, new ForwardFileSettings("application/pdf"),
                TestServices.Options(retries: 3));

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.FailureKind.Should().Be(HttpFailureKind.ContentType);
            ex.IsTransient.Should().BeFalse();
            ex.Response.Should().Contain("Please log in");
            ex.Url.Should().Be(ForwardServer.DownloadUrl);
            server.Downloads.Should().Be(1);
            server.UploadCount.Should().Be(0);
        }

        [Fact]
        public async Task A_missing_content_type_uses_the_default_MIME_type()
        {
            var server = new ForwardServer(n => Responses.Bytes(Data, contentType: null));
            var settings = new ForwardFileSettings("application/pdf") { DefaultMimeType = "application/pdf" };

            await ForwardAsync(server, settings);

            server.Uploads.Single().ContentType.Should().Be("application/pdf");
        }

        [Fact]
        public async Task A_missing_content_type_without_a_default_is_rejected()
        {
            var server = new ForwardServer(n => Responses.Bytes(Data, contentType: null));

            Func<Task> act = () => ForwardAsync(server, new ForwardFileSettings("application/pdf"));

            (await act.Should().ThrowAsync<HttpException>()).Which.FailureKind.Should().Be(HttpFailureKind.ContentType);
        }

        [Theory]
        [InlineData("image/*")]
        [InlineData("not a mime type")]
        public async Task An_invalid_default_MIME_type_is_rejected_before_any_request(string defaultMimeType)
        {
            var server = new ForwardServer(n => Pdf());

            Func<Task> act = () => ForwardAsync(server, new ForwardFileSettings { DefaultMimeType = defaultMimeType });

            await act.Should().ThrowAsync<ArgumentException>();
            server.Handler.Count.Should().Be(0);
        }

        [Fact]
        public async Task An_invalid_allowed_MIME_type_is_rejected_before_any_request()
        {
            var server = new ForwardServer(n => Pdf());

            Func<Task> act = () => ForwardAsync(server, new ForwardFileSettings("pdf"));

            await act.Should().ThrowAsync<ArgumentException>();
            server.Handler.Count.Should().Be(0);
        }

        [Fact]
        public async Task A_download_without_length_is_uploaded_chunked()
        {
            var server = new ForwardServer(n => Responses.Stream(new ScriptedStream(Data), "application/pdf"));

            await ForwardAsync(server, new ForwardFileSettings("application/pdf"));

            var upload = server.Uploads.Single();
            upload.ContentLength.Should().BeNull();
            upload.Body.Should().Equal(Data);
        }

        [Fact]
        public async Task A_download_without_length_fails_when_chunked_upload_is_not_allowed()
        {
            var server = new ForwardServer(n => Responses.Stream(new ScriptedStream(Data), "application/pdf"));
            var settings = new ForwardFileSettings("application/pdf") { AllowChunkedTransfer = false };

            Func<Task> act = () => ForwardAsync(server, settings);

            await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Content-Length*");
            server.UploadCount.Should().Be(0);
        }

        [Fact]
        public async Task A_download_that_breaks_during_the_upload_is_a_download_failure()
        {
            var server = new ForwardServer(n => Responses.Stream(ScriptedStream.Failing(Data.Take(20_000).ToArray()),
                "application/pdf"));
            var logger = new RecordingLogger();
            var settings = new ForwardFileSettings("application/pdf")
            {
                DownloadOptions = TestServices.Options(logger: logger),
                UploadOptions = TestServices.Options(logger: logger)
            };

            Func<Task> act = () => ForwardAsync(server, settings);

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.FailureKind.Should().Be(HttpFailureKind.Network);
            ex.IsTransient.Should().BeTrue();
            ex.Url.Should().Be(ForwardServer.DownloadUrl);

            var download = logger.Attempts.Single(a => a.Leg == HttpRequestLeg.Download);
            var upload = logger.Attempts.Single(a => a.Leg == HttpRequestLeg.Upload);
            download.Outcome.Kind.Should().Be(HttpOutcomeKind.Network);
            upload.Outcome.Kind.Should().Be(HttpOutcomeKind.Interrupted);
            upload.Outcome.Cause.Should().BeSameAs(download);
        }

        [Fact]
        public async Task A_download_that_breaks_during_the_upload_is_retried()
        {
            var server = new ForwardServer(n => n == 1
                ? Responses.Stream(ScriptedStream.Failing(Data.Take(20_000).ToArray()), "application/pdf")
                : Pdf());

            await ForwardAsync(server, new ForwardFileSettings("application/pdf"), TestServices.Options(retries: 1));

            server.Downloads.Should().Be(2);
            server.Uploads.Should().ContainSingle("only the second upload was received completely")
                .Which.Body.Should().Equal(Data);
        }

        [Fact]
        public async Task A_transient_upload_failure_repeats_the_whole_forward()
        {
            var server = new ForwardServer(n => Pdf(), n => n == 1 ? Responses.Status(503) : Responses.Status(201));
            var settings = new ForwardFileSettings("application/pdf") { UploadOptions = TestServices.Options(retries: 1) };

            await ForwardAsync(server, settings);

            server.Downloads.Should().Be(2);
            server.UploadCount.Should().Be(2);
        }

        [Fact]
        public async Task A_rejected_upload_is_an_upload_failure()
        {
            var server = new ForwardServer(n => Pdf(), n => Responses.Status(400, "quota exceeded"));

            Func<Task> act = () => ForwardAsync(server, new ForwardFileSettings("application/pdf"),
                TestServices.Options(retries: 3));

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.FailureKind.Should().Be(HttpFailureKind.StatusCode);
            ex.Status.Should().Be(400);
            ex.Url.Should().Be(ForwardServer.UploadUrl);
            ex.Response.Should().Be("quota exceeded");
            server.UploadCount.Should().Be(1);
        }

        [Fact]
        public async Task A_failed_download_sends_no_upload()
        {
            var server = new ForwardServer(n => Responses.Status(404, "gone"));

            Func<Task> act = () => ForwardAsync(server, new ForwardFileSettings("application/pdf"));

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.Status.Should().Be(404);
            ex.Url.Should().Be(ForwardServer.DownloadUrl);
            server.UploadCount.Should().Be(0);
        }

        [Fact]
        public async Task Both_legs_are_logged_as_one_operation()
        {
            var server = new ForwardServer(n => Pdf());
            var logger = new RecordingLogger();

            await ForwardAsync(server, new ForwardFileSettings("application/pdf"), TestServices.Options(logger: logger));

            logger.Attempts.Select(a => a.Leg).Should().BeEquivalentTo(new[] { HttpRequestLeg.Download, HttpRequestLeg.Upload });
            logger.Attempts.Should().OnlyContain(a => a.Outcome.IsSuccess);
            var operation = logger.Operations.Should().ContainSingle().Which;
            operation.Kind.Should().Be(HttpOperationKind.Forward);
            operation.Succeeded.Should().BeTrue();
            operation.Attempts.Should().HaveCount(2);
        }
    }
}
