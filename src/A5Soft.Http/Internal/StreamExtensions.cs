using System;
using System.Buffers;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace A5Soft.Http.Internal
{
    /// <summary>
    /// Extension (helper) methods for stream operations.
    /// </summary>
    internal static class StreamExtensions
    {
        private const int CopyBufferSize = 81920;


        internal static async Task CopyToTargetAsync(this Stream source, Stream target, CancellationToken ct)
        {
            var buffer = ArrayPool<byte>.Shared.Rent(CopyBufferSize);
            try
            {
                int read;
                // read errors are network errors, write errors are target errors
                while ((read = await source.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false)) > 0)
                {
                    try
                    {
                        await target.WriteAsync(buffer.AsMemory(0, read), ct)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex) when (IsTargetException(ex))
                    {
                        throw new TargetStreamException(ex);
                    }
                }

                try
                {
                    await target.FlushAsync(ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (IsTargetException(ex))
                {
                    throw new TargetStreamException(ex);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        internal static async Task CopyToTargetAsync(this Stream source, Func<CancellationToken, Task<Stream>> targetFactory,
            CancellationToken ct)
        {
            Stream target;
            try
            {
                target = await targetFactory(ct)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex.IsTargetException())
            {
                throw new TargetStreamException(ex);
            }

            if (null == target) throw new InvalidOperationException("Target stream factory returned null.");

            using (target)
            {
                await source.CopyToTargetAsync(target, ct)
                    .ConfigureAwait(false);
            }
        }

        internal static bool IsTargetException(this Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException;
        }

        internal static StreamContent CreateFileContent(this Stream source, MediaTypeHeaderValue mediaType, long? length)
        {
            var content = new StreamContent(source, CopyBufferSize);
            content.Headers.ContentType = mediaType;

            // an unknown length (e.g. a decompressed download) is sent with chunked transfer encoding
            if (length.HasValue) content.Headers.ContentLength = length;

            return content;
        }
    }
}
