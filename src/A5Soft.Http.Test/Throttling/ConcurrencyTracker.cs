using System;
using System.Collections.Concurrent;
using System.Threading;

namespace A5Soft.Http.Tests.Throttling
{
    /// <summary>
    /// Counts how many requests of each group are inside the scripted server at the same time.
    /// </summary>
    public sealed class ConcurrencyTracker
    {
        private readonly ConcurrentDictionary<string, Counter> _counters =
            new ConcurrentDictionary<string, Counter>(StringComparer.OrdinalIgnoreCase);


        public IDisposable Enter(string group)
        {
            var counter = _counters.GetOrAdd(group, g => new Counter());
            counter.Enter();
            return counter;
        }

        public int Max(string group) => _counters.TryGetValue(group, out var counter) ? counter.Max : 0;


        private sealed class Counter : IDisposable
        {
            private int _current;
            private int _max;

            public int Max => Volatile.Read(ref _max);

            public void Enter()
            {
                var current = Interlocked.Increment(ref _current);
                while (true)
                {
                    var max = Volatile.Read(ref _max);
                    if (current <= max || Interlocked.CompareExchange(ref _max, current, max) == max) return;
                }
            }

            public void Dispose() => Interlocked.Decrement(ref _current);
        }
    }
}
