using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace A5Soft.Http.Internal
{
    /// <summary>
    /// Wraps a response body stream that is read while it arrives:
    /// <list type="bullet">
    /// <item><description>a read that receives no data for the idle timeout fails with an
    /// <see cref="IOException"/> (inner <see cref="TimeoutException"/>), classified as a timeout;</description></item>
    /// <item><description>a read failure is remembered (<see cref="ReadFailure"/>), so that an interrupted
    /// download that is forwarded as an upload body is not reported as an upload failure.</description></item>
    /// </list>
    /// Cancellation by the caller is not recorded as a read failure. The idle timeout applies to asynchronous
    /// reads, on runtimes that cancel response stream reads.
    /// </summary>
    internal sealed class ResponseReadStream : Stream
    {
        private static readonly TimeSpan MaxTimerSpan = TimeSpan.FromMilliseconds(int.MaxValue - 1);

        private readonly Stream _inner;
        private readonly TimeSpan? _idleTimeout;
        // the idle timer, reset before every read (no allocation per read)
        private CancellationTokenSource _idleCts;
        // the idle timer linked with the caller's token, cached for that token (the same for a whole copy)
        private CancellationTokenSource _linkedCts;
        private CancellationToken _linkedFor;


        public ResponseReadStream(Stream inner, TimeSpan? idleTimeout)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _idleTimeout = idleTimeout.HasValue && idleTimeout.Value > TimeSpan.Zero
                ? (idleTimeout.Value > MaxTimerSpan ? MaxTimerSpan : idleTimeout.Value)
                : (TimeSpan?)null;
        }


        public Exception ReadFailure { get; private set; }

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
            try
            {
                return _inner.Read(buffer, offset, count);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                ReadFailure = ex;
                throw;
            }
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            return ReadAsync(new Memory<byte>(buffer, offset, count), cancellationToken).AsTask();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            if (!_idleTimeout.HasValue)
            {
                try
                {
                    return await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (!(ex is OperationCanceledException))
                {
                    ReadFailure = ex;
                    throw;
                }
            }

            // the stream has already timed out: the connection was aborted
            if (ReadFailure is IOException && ReadFailure.InnerException is TimeoutException) throw ReadFailure;

            var token = GetReadToken(cancellationToken);
            _idleCts.CancelAfter(_idleTimeout.Value);
            try
            {
                return await _inner.ReadAsync(buffer, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested
                && _idleCts.IsCancellationRequested)
            {
                var failure = new IOException(
                    $"No data was received for {_idleTimeout.Value.TotalSeconds:0.###} s while reading the response body.",
                    new TimeoutException());
                ReadFailure = failure;
                throw failure;
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                ReadFailure = ex;
                throw;
            }
            finally
            {
                // no idle timer between reads (e.g. while the consumer writes the data elsewhere)
                if (!_idleCts.IsCancellationRequested) _idleCts.CancelAfter(Timeout.Infinite);
            }
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();


        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
                _linkedCts?.Dispose();
                _idleCts?.Dispose();
            }
            base.Dispose(disposing);
        }


        /// <summary>
        /// Gets the token for a read: the idle timer, linked with the caller's token if it can be cancelled.
        /// The linked source is created once per caller token, not per read.
        /// </summary>
        private CancellationToken GetReadToken(CancellationToken callerToken)
        {
            if (null == _idleCts) _idleCts = new CancellationTokenSource();
            if (!callerToken.CanBeCanceled) return _idleCts.Token;

            if (null == _linkedCts || _linkedFor != callerToken)
            {
                _linkedCts?.Dispose();
                _linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_idleCts.Token, callerToken);
                _linkedFor = callerToken;
            }

            return _linkedCts.Token;
        }
    }
}
