using System;
using System.Buffers;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace A5Soft.Http.Internal
{
    /// <summary>
    /// Extension (helper) methods for reading <see cref="HttpContent"/>.
    /// </summary>
    internal static class HttpContentExtensions
    {
        private const int MaxErrorBodyBytes = 1024 * 1024;
        private const int ErrorReadChunkBytes = 16384;
        private static readonly Encoding Utf32BigEndian = new UTF32Encoding(bigEndian: true, byteOrderMark: true);


        /// <summary>
        /// Reads a successful response as a string. A charset that cannot be resolved throws
        /// <see cref="InvalidOperationException"/> (unless an encoding is forced).
        /// </summary>
        internal static async Task<string> ReadBodyAsStringAsync(this HttpContent content, Encoding forcedEncoding,
            string url)
        {
            if (null == content) return string.Empty;

            var encoding = forcedEncoding ?? GetCharsetEncoding(content, true, url) ?? Encoding.UTF8;
            var detectByteOrderMark = null == forcedEncoding;

            // the content is buffered (ResponseContentRead): its stream is a seekable view of that buffer
            var stream = await content.ReadAsStreamAsync().ConfigureAwait(false);

            // the buffer itself, if the runtime exposes it: no copy at all
            if (stream is MemoryStream memory && memory.TryGetBuffer(out var buffer))
                return Decode(buffer.AsSpan((int)memory.Position), encoding, detectByteOrderMark);

            if (stream.CanSeek && stream.Length - stream.Position <= int.MaxValue)
            {
                var length = (int)(stream.Length - stream.Position);
                if (length < 1) return string.Empty;

                // one pooled copy and one string: no reader buffers, no StringBuilder
                var bytes = ArrayPool<byte>.Shared.Rent(length);
                try
                {
                    var total = 0;
                    int read;
                    while (total < length && (read = stream.Read(bytes, total, length - total)) > 0) total += read;
                    return Decode(new ReadOnlySpan<byte>(bytes, 0, total), encoding, detectByteOrderMark);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(bytes);
                }
            }

            // not expected for a buffered content
            using (var reader = new StreamReader(stream, encoding, detectByteOrderMark, 4096, leaveOpen: true))
            {
                return reader.ReadToEnd();
            }
        }

        internal static async Task<string> TryReadErrorResponseAsync(this HttpContent content,
            IHttpRequestOptions options, CancellationToken ct)
        {
            if (null == content) return null;

            var chunk = ArrayPool<byte>.Shared.Rent(ErrorReadChunkBytes);
            try
            {
                // sized from Content-Length if known: no doubling and copying as the body arrives
                var capacity = (int)Math.Min(content.Headers.ContentLength ?? ErrorReadChunkBytes, MaxErrorBodyBytes);

                // the idle timeout also guards a server that stops sending an error body
                using (var stream = new ResponseReadStream(await content.ReadAsStreamAsync().ConfigureAwait(false),
                    TimeSpan.FromSeconds(5)))
                using (var buffer = new MemoryStream(capacity))
                {
                    while (buffer.Length < MaxErrorBodyBytes)
                    {
                        var toRead = (int)Math.Min(chunk.Length, MaxErrorBodyBytes - buffer.Length);
                        var read = await stream.ReadAsync(chunk.AsMemory(0, toRead), ct)
                            .ConfigureAwait(false);
                        if (read <= 0) break;
                        buffer.Write(chunk, 0, read);
                    }

                    // decode the buffer itself, not a copy of it
                    buffer.TryGetBuffer(out var bytes);
                    var encoding = options.ResponseEncoding ?? GetCharsetEncoding(content, false, null) ?? Encoding.UTF8;
                    return Decode(bytes.AsSpan(), encoding, null == options.ResponseEncoding);
                }
            }
            catch (Exception)
            {
                // not relevant, the request has already failed
                return null;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(chunk);
            }
        }


        /// <summary>
        /// Decodes like <see cref="StreamReader"/>: a byte order mark (if detection is on) selects the encoding,
        /// otherwise the encoding's own preamble is skipped.
        /// </summary>
        private static string Decode(ReadOnlySpan<byte> bytes, Encoding encoding, bool detectByteOrderMark)
        {
            if (bytes.IsEmpty) return string.Empty;

            if (detectByteOrderMark)
            {
                var detected = DetectByteOrderMark(bytes, out var markLength);
                if (null != detected) return detected.GetString(bytes.Slice(markLength));
            }

            var preamble = encoding.Preamble;
            if (!preamble.IsEmpty && bytes.StartsWith(preamble)) bytes = bytes.Slice(preamble.Length);

            return encoding.GetString(bytes);
        }

        private static Encoding DetectByteOrderMark(ReadOnlySpan<byte> bytes, out int length)
        {
            length = 0;
            if (bytes.Length < 2) return null;

            if (bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                length = 2;
                return Encoding.BigEndianUnicode;
            }

            if (bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                if (bytes.Length >= 4 && bytes[2] == 0 && bytes[3] == 0)
                {
                    length = 4;
                    return Encoding.UTF32;
                }

                length = 2;
                return Encoding.Unicode;
            }

            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                length = 3;
                return Encoding.UTF8;
            }

            if (bytes.Length >= 4 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 0xFE && bytes[3] == 0xFF)
            {
                length = 4;
                return Utf32BigEndian;
            }

            return null;
        }

        /// <summary>
        /// Gets the encoding of the response charset: null if there is none (or "none"), so that a byte order mark
        /// or UTF-8 is used. A charset that cannot be resolved throws (successful responses) or gives null
        /// (error responses).
        /// </summary>
        private static Encoding GetCharsetEncoding(HttpContent content, bool throwIfUnknown, string url)
        {
            var charset = content?.Headers.ContentType?.CharSet?.Trim().Trim('"', '\'');
            if (string.IsNullOrEmpty(charset) || charset.Equals("none", StringComparison.OrdinalIgnoreCase))
                return null;

            if (charset.Equals("utf-8", StringComparison.OrdinalIgnoreCase)) return Encoding.UTF8;   // the common case, no lookup

            try
            {
                return Encoding.GetEncoding(charset);
            }
            catch (ArgumentException) when (throwIfUnknown)
            {
                throw new InvalidOperationException(
                    $"The response charset '{charset}' is not supported. Register the code page provider at startup " +
                    "(Encoding.RegisterProvider(CodePagesEncodingProvider.Instance), package System.Text.Encoding.CodePages) " +
                    $"or set {nameof(IHttpRequestOptions.ResponseEncoding)}. Url: {url}");
            }
            catch (ArgumentException)
            {
                // an error response: fall back to UTF-8
                return null;
            }
        }
    }
}
