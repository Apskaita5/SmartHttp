using A5Soft.Http.Tests.Infrastructure;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace A5Soft.Http.Tests.Forward
{
    /// <summary>
    /// A scripted pair of servers for file forwarding: GET requests are downloads, POST requests are uploads.
    /// An upload is read completely by the "server", which pulls the forwarded download through the library,
    /// so a download that breaks off fails in the middle of the upload, as it would on the wire.
    /// </summary>
    public sealed class ForwardServer
    {
        public const string DownloadUrl = "http://source.test/files/report.pdf";
        public const string UploadUrl = "http://target.test/upload";

        private readonly Func<int, HttpResponseMessage> _download;
        private readonly Func<int, HttpResponseMessage> _upload;
        private readonly ConcurrentQueue<UploadCapture> _uploads = new ConcurrentQueue<UploadCapture>();
        private int _downloads;
        private int _uploadCount;


        /// <param name="download">the download response by the 1-based number of the download</param>
        /// <param name="upload">the upload response by the 1-based number of the upload (default: 201)</param>
        public ForwardServer(Func<int, HttpResponseMessage> download, Func<int, HttpResponseMessage> upload = null)
        {
            _download = download;
            _upload = upload ?? (number => Responses.Status(201, "stored"));
            Handler = new FakeHandler(RespondAsync);
        }


        public FakeHandler Handler { get; }

        public int Downloads => Volatile.Read(ref _downloads);

        public int UploadCount => Volatile.Read(ref _uploadCount);

        /// <summary>
        /// The uploads that were received completely.
        /// </summary>
        public IReadOnlyList<UploadCapture> Uploads => _uploads.ToList();


        public static Func<HttpRequestMessage> Download(string url = DownloadUrl)
        {
            return () => new HttpRequestMessage(HttpMethod.Get, url);
        }

        public static Func<HttpRequestMessage> Upload(string url = UploadUrl)
        {
            return () => new HttpRequestMessage(HttpMethod.Post, url);
        }


        private async Task<HttpResponseMessage> RespondAsync(HttpRequestMessage request, int number,
            CancellationToken ct)
        {
            if (request.Method == HttpMethod.Get) return _download(Interlocked.Increment(ref _downloads));

            var uploadNumber = Interlocked.Increment(ref _uploadCount);
            _uploads.Enqueue(await UploadCapture.ReadAsync(request).ConfigureAwait(false));
            return _upload(uploadNumber);
        }
    }

    /// <summary>
    /// An upload as the target server received it.
    /// </summary>
    public sealed class UploadCapture
    {
        private UploadCapture(string contentType, long? contentLength, byte[] body, IReadOnlyList<UploadPart> parts)
        {
            ContentType = contentType;
            ContentLength = contentLength;
            Body = body;
            Parts = parts;
        }


        public string ContentType { get; }

        /// <summary>
        /// The announced length; null - sent with chunked transfer encoding.
        /// </summary>
        public long? ContentLength { get; }

        /// <summary>
        /// The raw body (raw mode); null in the multipart mode.
        /// </summary>
        public byte[] Body { get; }

        public IReadOnlyList<UploadPart> Parts { get; }

        public UploadPart Part(string name) => Parts.Single(p => p.Name == name);


        public static async Task<UploadCapture> ReadAsync(HttpRequestMessage request)
        {
            var content = request.Content;
            if (null == content) return new UploadCapture(null, null, null, Array.Empty<UploadPart>());

            var contentType = content.Headers.ContentType?.MediaType;
            var length = content.Headers.ContentLength;

            if (content is MultipartFormDataContent multipart)
            {
                var parts = new List<UploadPart>();
                foreach (var part in multipart)
                {
                    var disposition = part.Headers.ContentDisposition;
                    parts.Add(new UploadPart(
                        disposition?.Name?.Trim('"'),
                        (disposition?.FileNameStar ?? disposition?.FileName)?.Trim('"'),
                        part.Headers.ContentType?.MediaType,
                        await part.ReadAsByteArrayAsync().ConfigureAwait(false)));
                }

                return new UploadCapture(contentType, length, null, parts);
            }

            return new UploadCapture(contentType, length, await content.ReadAsByteArrayAsync().ConfigureAwait(false),
                Array.Empty<UploadPart>());
        }
    }

    public sealed class UploadPart
    {
        public UploadPart(string name, string fileName, string contentType, byte[] data)
        {
            Name = name;
            FileName = fileName;
            ContentType = contentType;
            Data = data;
        }

        public string Name { get; }

        public string FileName { get; }

        public string ContentType { get; }

        public byte[] Data { get; }
    }
}
