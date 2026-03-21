using System;

namespace TestServerSimulation
{
    public class ServerQueue
    {
        private DateTime _nextFreeTime;

        public ServerQueue()
        {
            _nextFreeTime = DateTime.MinValue;
        }

        public int Enqueue(DateTime arrival, int duration)
        {
            if (arrival > _nextFreeTime)
                _nextFreeTime = arrival;

            var start = _nextFreeTime;

            _nextFreeTime = start.AddMilliseconds(duration);

            return (int)(start - arrival).TotalMilliseconds;
        }
    }
}
