using A5Soft.SmartHttp.DTOs;
using A5Soft.SmartHttp.Persistence;
using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Threading;

namespace A5Soft.SmartHttp
{
    // ═══════════════════════════════════════════════════════════════════════════
    //  RetryStatistics
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Collects lifetime counters and a bounded sliding window of recent request
    /// outcome events. All methods are thread-safe.
    /// </summary>
    public class RetryStatistics
    {
        private readonly int _windowSize;
        private readonly ConcurrentQueue<RetryEvent> _events = new ConcurrentQueue<RetryEvent>();
        private long _totalRequests, _totalSuccesses, _totalFailures;

        /// <summary>
        /// Collects lifetime counters and a bounded sliding window of recent request
        /// outcome events. All methods are thread-safe.
        /// </summary>
        /// <param name="windowSize">
        /// Maximum number of recent events to retain. Older events are evicted FIFO.
        /// </param>
        public RetryStatistics(int windowSize) => _windowSize = windowSize;

        /// <summary>Records an ultimately successful request (after 0 or more retries).</summary>
        /// <param name="attempts">Total attempts made including the successful one.</param>
        public void RecordSuccess(int attempts)
        {
            Interlocked.Increment(ref _totalRequests);
            Interlocked.Increment(ref _totalSuccesses);
            Enqueue(new RetryEvent(true, attempts, null));
        }

        /// <summary>Records a single attempt that returned a retryable HTTP error.</summary>
        public void RecordFailure(HttpStatusCode code, int attempt)
        {
            Interlocked.Increment(ref _totalFailures);
            Enqueue(new RetryEvent(false, attempt, code));
        }

        /// <summary>Records an attempt that threw a transport-level exception.</summary>
        public void RecordException(int attempt) => RecordFailure(0, attempt);

        private void Enqueue(RetryEvent e)
        {
            _events.Enqueue(e);
            while (_events.Count > _windowSize) _events.TryDequeue(out _);
        }

        /// <summary>Returns a point-in-time snapshot of all statistics.</summary>
        public RetrySnapshot GetSnapshot()
        {
            var events = _events.ToArray();
            return new RetrySnapshot
            {
                TotalRequests = Interlocked.Read(ref _totalRequests),
                TotalSuccesses = Interlocked.Read(ref _totalSuccesses),
                TotalFailures = Interlocked.Read(ref _totalFailures),
                RecentSuccessRate = events.Length == 0 ? 0 :
                    events.Count(e => e.Succeeded) / (double)events.Length,
                AvgAttemptsOnSuccess = events.Where(e => e.Succeeded)
                    .Select(e => e.Attempts).DefaultIfEmpty(0).Average(),
                StatusCodeBreakdown = events.Where(e => e.StatusCode.HasValue)
                    .GroupBy(e => e.StatusCode!.Value)
                    .ToDictionary(g => g.Key.ToString(), g => g.Count())
            };
        }

        // ── persistence ───────────────────────────────────────────────────────

        /// <summary>Exports counters and sliding window for persistence.</summary>
        public StatisticsState ExportState() => new StatisticsState()
        {
            TotalRequests = Interlocked.Read(ref _totalRequests),
            TotalSuccesses = Interlocked.Read(ref _totalSuccesses),
            TotalFailures = Interlocked.Read(ref _totalFailures),
            RecentEvents = _events.ToList().Select(e => new RetryEventState
            {
                Succeeded = e.Succeeded,
                Attempts = e.Attempts,
                StatusCode = e.StatusCode.HasValue ? (int?)e.StatusCode.Value : null,
                OccurredAt = DateTimeOffset.UtcNow   // approximation: events carry no timestamp
            }).ToList()
        };

        /// <summary>Restores counters and sliding window from a persisted snapshot.</summary>
        public void ImportState(StatisticsState s)
        {
            Interlocked.Exchange(ref _totalRequests, s.TotalRequests);
            Interlocked.Exchange(ref _totalSuccesses, s.TotalSuccesses);
            Interlocked.Exchange(ref _totalFailures, s.TotalFailures);

            while (_events.TryDequeue(out _)) { }
            foreach (var e in s.RecentEvents)
                _events.Enqueue(new RetryEvent(
                    e.Succeeded, e.Attempts,
                    e.StatusCode.HasValue ? (HttpStatusCode?)e.StatusCode.Value : null));
        }
    }
}
