using A5Soft.Http.Diagnostics;
using A5Soft.Http.Diagnostics.Context;
using A5Soft.Http.Logging.Dal.Internal;
using A5Soft.Http.Logging.Dal.Records;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace A5Soft.Http.Logging.Dal
{
    /// <summary>
    /// An <see cref="IHttpLogger"/> that stores every attempt and operation in a database through
    /// A5Soft.DAL, one database (SQLite file) per UTC month.
    /// </summary>
    /// <remarks>
    /// <para>The request thread only puts the context in a queue (the contexts no longer change once
    /// logged); a background task turns them into rows and writes them in batches, one transaction
    /// per month and batch. Requests are never slowed down: when the queue is full, entries are
    /// dropped and counted (<see cref="Dropped"/>); a batch that cannot be written after
    /// <see cref="DalHttpLoggerOptions.WriteRetries"/> retries is dropped too (<see cref="Failed"/>),
    /// and the error is written to <see cref="Trace"/>.</para>
    /// <para>An operation and all its attempts go to the month the operation started.</para>
    /// <para>Create one logger for the life of the application and dispose it at shutdown, which
    /// writes what is still queued (up to <see cref="DalHttpLoggerOptions.ShutdownTimeout"/>).
    /// A crash loses at most the entries of the last <see cref="DalHttpLoggerOptions.FlushInterval"/>.</para>
    /// <para>Old months are deleted outside the process: delete the month's database (for SQLite:
    /// the file, with its -wal and -shm files if any). Only the current and the previous month are
    /// written to.</para>
    /// </remarks>
    public sealed class DalHttpLogger : IHttpLogger, IDisposable
    {
        private readonly DalHttpLoggerOptions _options;
        private readonly HttpLogRecordFactory _factory;
        private readonly IHttpLogStore _store;
        private readonly LogQueue _queue;
        private readonly Task _writer;
        private long _dropped;
        private long _failed;
        private long _written;
        private int _disposed;


        /// <summary>
        /// Creates the logger and starts its background writer.
        /// </summary>
        /// <param name="options">the settings; <see cref="DalHttpLoggerOptions.AgentFactory"/> is required</param>
        public DalHttpLogger(DalHttpLoggerOptions options)
            : this(options, new DalHttpLogStore(options?.AgentFactory)) { }

        /// <summary>
        /// For tests: the logger with another store.
        /// </summary>
        internal DalHttpLogger(DalHttpLoggerOptions options, IHttpLogStore store)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _options.Validate();
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _factory = new HttpLogRecordFactory(_options);

            _queue = new LogQueue(_options.QueueCapacity);
            _writer = Task.Run(RunAsync);
        }


        /// <inheritdoc />
        public HttpLogPolicy Policy => _options.Policy;

        /// <summary>Entries dropped because the queue was full (or the logger was disposed).</summary>
        public long Dropped => Interlocked.Read(ref _dropped);

        /// <summary>Entries lost because their batch could not be written.</summary>
        public long Failed => Interlocked.Read(ref _failed);

        /// <summary>Entries written.</summary>
        public long Written => Interlocked.Read(ref _written);


        /// <inheritdoc />
        public void LogAttempt(HttpAttemptContext attempt) => Enqueue(attempt);

        /// <inheritdoc />
        public void LogOperation(HttpOperationContext operation) => Enqueue(operation);

        /// <summary>
        /// Stops accepting entries and writes those still queued (waits up to
        /// <see cref="DalHttpLoggerOptions.ShutdownTimeout"/>).
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1) return;

            _queue.Complete();
            try
            {
                if (!_writer.Wait(_options.ShutdownTimeout))
                    Trace.TraceWarning("A5Soft.Http.Logging.Dal: the log queue was not written completely at shutdown.");
            }
            catch (AggregateException ex)
            {
                Trace.TraceError($"A5Soft.Http.Logging.Dal: the log writer failed: {ex.InnerException}");
            }
            finally
            {
                _store.Dispose();
            }
        }


        private void Enqueue(object context)
        {
            if (null == context) return;
            if (!_queue.TryWrite(context)) Interlocked.Increment(ref _dropped);
        }

        private async Task RunAsync()
        {
            var batch = new List<object>(_options.BatchSize);

            while (true)
            {
                if (_queue.IsEmpty)
                {
                    if (_queue.IsCompleted) return;
                    await _queue.WaitAsync(Timeout.InfiniteTimeSpan).ConfigureAwait(false);
                    continue;
                }

                await CollectBatchAsync(batch).ConfigureAwait(false);
                await WriteBatchAsync(batch).ConfigureAwait(false);
                batch.Clear();
            }
        }

        /// <summary>
        /// Collects up to BatchSize entries, waiting at most FlushInterval after the first one
        /// (not at all once the logger is being disposed).
        /// </summary>
        private async Task CollectBatchAsync(List<object> batch)
        {
            var watch = Stopwatch.StartNew();
            while (true)
            {
                while (batch.Count < _options.BatchSize && _queue.TryRead(out var item)) batch.Add(item);
                if (batch.Count >= _options.BatchSize || _queue.IsCompleting) return;

                var remaining = _options.FlushInterval - watch.Elapsed;
                if (remaining <= TimeSpan.Zero) return;

                await _queue.WaitAsync(remaining).ConfigureAwait(false);
            }
        }

        private async Task WriteBatchAsync(List<object> batch)
        {
            // rows by month; an operation and its attempts go to the month the operation started
            var months
                = new SortedDictionary<DateTime, (List<HttpAttemptRecord> Attempts, List<HttpOperationRecord> Operations)>();
            foreach (var item in batch)
            {
                try
                {
                    if (item is HttpAttemptContext attempt)
                        GetMonth(months, attempt.Operation.StartedUtc).Attempts.Add(_factory.CreateAttempt(attempt));
                    else if (item is HttpOperationContext operation)
                        GetMonth(months, operation.StartedUtc).Operations.Add(_factory.CreateOperation(operation));
                }
                catch (Exception ex)
                {
                    Interlocked.Increment(ref _failed);
                    Trace.TraceError($"A5Soft.Http.Logging.Dal: a log entry could not be converted: {ex}");
                }
            }

            foreach (var month in months)
            {
                var count = month.Value.Attempts.Count + month.Value.Operations.Count;
                if (await TryWriteAsync(month.Key, month.Value.Attempts, month.Value.Operations).ConfigureAwait(false))
                    Interlocked.Add(ref _written, count);
                else
                    Interlocked.Add(ref _failed, count);
            }
        }

        private async Task<bool> TryWriteAsync(DateTime month, List<HttpAttemptRecord> attempts,
            List<HttpOperationRecord> operations)
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    await _store.WriteAsync(month, attempts, operations).ConfigureAwait(false);
                    return true;
                }
                catch (Exception ex)
                {
                    // reopen the month's database on the next try (e.g. its file was deleted or locked)
                    _store.Reset(month);
                    foreach (var record in attempts) record.Id = null;
                    foreach (var record in operations) record.Id = null;

                    if (attempt >= _options.WriteRetries)
                    {
                        Trace.TraceError($"A5Soft.Http.Logging.Dal: {attempts.Count + operations.Count} log entries " +
                            $"for {month:yyyy-MM} could not be written and were dropped: {ex}");
                        return false;
                    }
                }

                await Task.Delay(_options.WriteRetryDelay).ConfigureAwait(false);
            }
        }

        private static (List<HttpAttemptRecord> Attempts, List<HttpOperationRecord> Operations) GetMonth(
            SortedDictionary<DateTime, (List<HttpAttemptRecord> Attempts, List<HttpOperationRecord> Operations)> months,
            DateTimeOffset operationStartedUtc)
        {
            var month = HttpLogRecordFactory.MonthOf(operationStartedUtc);
            if (!months.TryGetValue(month, out var lists))
            {
                lists = (new List<HttpAttemptRecord>(), new List<HttpOperationRecord>());
                months[month] = lists;
            }
            return lists;
        }
    }
}
