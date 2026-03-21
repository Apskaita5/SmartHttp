using System;

namespace TestServerSimulation
{
    public class AdaptiveThrottle
    {
        public int QueueThreshold { get; private set; } = 200;

        private readonly Random _rnd = new Random();

        public void Update(int queueDelay)
        {
            if (queueDelay > QueueThreshold)
                QueueThreshold = (int)(QueueThreshold * 1.05);

            if (_rnd.NextDouble() < 0.01)
                QueueThreshold = Math.Max(50, (int)(QueueThreshold * 0.95));
        }

        public bool ShouldThrottle(int queueDelay)
        {
            return queueDelay > QueueThreshold;
        }
    }
}
