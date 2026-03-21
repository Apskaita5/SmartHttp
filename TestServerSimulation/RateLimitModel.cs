using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace TestServerSimulation
{
    public class RateLimitModel
    {
        private readonly Random _rnd = new Random();

        public int RequestsPerSecond { get; private set; }

        private DateTime _nextChange;

        public RateLimitModel(DateTime start)
        {
            RequestsPerSecond = 50;
            _nextChange = start.AddDays(15);
        }

        public void Update(DateTime time)
        {
            if (time < _nextChange)
                return;

            int drift = _rnd.Next(-10, 10);

            RequestsPerSecond = Math.Max(10, RequestsPerSecond + drift);

            _nextChange = time.AddDays(10 + _rnd.Next(10));
        }
    }
}
