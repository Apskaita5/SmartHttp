using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace TestServerSimulation
{
    public class SimulationClock
    {
        public DateTime CurrentTime { get; private set; }

        public SimulationClock()
        {
            CurrentTime = DateTime.Now;
        }

        public void AdvanceMilliseconds(int ms)
        {
            CurrentTime += TimeSpan.FromMilliseconds(ms);
        }

        public void Advance(TimeSpan span)
        {
            CurrentTime += span;
        }
    }
}
