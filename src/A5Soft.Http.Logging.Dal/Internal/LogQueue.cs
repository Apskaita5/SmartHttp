using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace A5Soft.Http.Logging.Dal.Internal
{
    /// <summary>
    /// A bounded queue: many writers (request threads), one reader (the logger's background task).
    /// Writing never blocks: when the queue is full, the entry is refused.
    /// </summary>
    internal sealed class LogQueue
    {
        private readonly ConcurrentQueue<object> _items = new ConcurrentQueue<object>();
        private readonly SemaphoreSlim _signal = new SemaphoreSlim(0);
        private readonly int _capacity;
        private int _count;
        private volatile bool _completing;


        public LogQueue(int capacity)
        {
            _capacity = capacity;
        }


        /// <summary>Whether <see cref="Complete"/> has been called.</summary>
        public bool IsCompleting => _completing;

        /// <summary>Completed and nothing left to read.</summary>
        public bool IsCompleted => _completing && _items.IsEmpty;

        public bool IsEmpty => _items.IsEmpty;


        /// <summary>
        /// Adds an entry; false if the queue is full or completed.
        /// </summary>
        public bool TryWrite(object item)
        {
            if (_completing) return false;

            if (Interlocked.Increment(ref _count) > _capacity)
            {
                Interlocked.Decrement(ref _count);
                return false;
            }

            _items.Enqueue(item);
            _signal.Release();
            return true;
        }

        public bool TryRead(out object item)
        {
            if (!_items.TryDequeue(out item)) return false;

            Interlocked.Decrement(ref _count);
            return true;
        }

        /// <summary>
        /// Waits until an entry may have arrived, the queue is completed, or the timeout passes.
        /// </summary>
        public Task WaitAsync(TimeSpan timeout) => _signal.WaitAsync(timeout);

        /// <summary>
        /// Refuses further entries and wakes the reader.
        /// </summary>
        public void Complete()
        {
            _completing = true;
            _signal.Release();
        }
    }
}
