using System;

namespace TestServerSimulation
{
    public class FailureBurstModel
    {
        private readonly Random _rnd = new Random();

        public bool Active { get; private set; }

        private DateTime _burstEnd;

        public void Update(DateTime now)
        {
            if (Active && now > _burstEnd)
                Active = false;

            if (!Active && _rnd.NextDouble() < 0.0005)
            {
                Active = true;
                _burstEnd = now.AddMinutes(_rnd.Next(10, 120));
            }
        }

        public double Multiplier => Active ? 5 : 1;
    }
}
