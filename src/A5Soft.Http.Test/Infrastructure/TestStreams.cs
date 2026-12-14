using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace A5Soft.Http.Tests.Infrastructure
{
    /// <summary>
    /// A read-only, non-seekable body stream: hands out its data, then ends, stalls or fails.
    /// Non-seekable, so a <see cref="System.Net.Http.StreamContent"/> over it has no length,
    /// like a response with chunked transfer encoding.
    /// </summary>
    public class ScriptedStream : Stream
    {
        public enum Ending
        {
            /// <summary>The body ends normally.</summary>
            End,
            /// <summary>No more data ever arrives (until the read is cancelled).</summary>
            Stall,
            /// <summary>The connection breaks.</summary>
            Fail
        }

        private readonly byte[] _data;
        private readonly Ending _ending;
        private readonly int _chunkSize;
        private readonly TimeSpan _chunkDelay;
        private int _position;


        /// <param name="data">the data delivered before the ending</param>
        /// <param name="ending">what happens after the data</param>
        /// <param name="chunkSize">the most bytes one read returns</param>
        /// <param name="chunkDelay">the wait before each chunk (a slow but steady server)</param>
        public ScriptedStream(byte[] data, Ending ending = Ending.End, int chunkSize = 4096,
            TimeSpan chunkDelay = default)
        {
            _data = data ?? Array.Empty<byte>();
            _ending = ending;
            _chunkSize = Math.Max(1, chunkSize);
            _chunkDelay = chunkDelay;
        }


        public static ScriptedStream Stalling(byte[] data) => new ScriptedStream(data, Ending.Stall);

        public static ScriptedStream Failing(byte[] data) => new ScriptedStream(data, Ending.Fail);

        public static ScriptedStream Trickle(byte[] data, int chunkSize, TimeSpan chunkDelay)
            => new ScriptedStream(data, Ending.End, chunkSize, chunkDelay);


        public int BytesRead => Volatile.Read(ref _position);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }


        public override int Read(byte[] buffer, int offset, int count)
        {
            return ReadAsync(new Memory<byte>(buffer, offset, count), CancellationToken.None)
                .AsTask().GetAwaiter().GetResult();
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            return ReadAsync(new Memory<byte>(buffer, offset, count), cancellationToken).AsTask();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            if (_position < _data.Length)
            {
                if (_chunkDelay > TimeSpan.Zero) await Task.Delay(_chunkDelay, cancellationToken).ConfigureAwait(false);

                var count = Math.Min(Math.Min(buffer.Length, _chunkSize), _data.Length - _position);
                _data.AsMemory(_position, count).CopyTo(buffer);
                _position += count;
                return count;
            }

            switch (_ending)
            {
                case Ending.Stall:
                    await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
                    return 0;
                case Ending.Fail:
                    throw new IOException("The connection was reset by the test server.");
                default:
                    return 0;
            }
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>
    /// A download target that fails on the first write (e.g. a full disk).
    /// </summary>
    public sealed class FailingWriteStream : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count)
            => throw new IOException("There is not enough space on the disk.");

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => throw new IOException("There is not enough space on the disk.");

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            => throw new IOException("There is not enough space on the disk.");
    }
}
