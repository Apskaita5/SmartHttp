using System;
using System.Collections.Generic;

namespace TestServerSimulation
{
    class Program
    {
        static void Main()
        {
            var clock = new SimulationClock();

            var rateLimit = new RateLimitModel(clock.CurrentTime);
            var throttle = new AdaptiveThrottle();
            var burst = new FailureBurstModel();

            var behavior = new ServerBehaviorModel(
                0.001,
                rateLimit,
                throttle,
                burst);

            IDelayProvider delayProvider = new FixedDelayProvider();

            var queue = new ServerQueue();

            var server = new SimulatedServer(
                delayProvider,
                behavior,
                clock,
                queue,
                5);

            var sessions = new List<SessionStats>();

            var rnd = new Random();

            DateTime simulationEnd = clock.CurrentTime.AddMonths(3);

            DateTime nextDecayStart = clock.CurrentTime.AddDays(rnd.Next(10, 20));
            DateTime decayEnd = DateTime.MinValue;

            while (clock.CurrentTime < simulationEnd)
            {
                if (clock.CurrentTime >= nextDecayStart &&
                    clock.CurrentTime < decayEnd)
                {
                    behavior.SetSevereDecay(true);
                }
                else
                {
                    behavior.SetSevereDecay(false);

                    if (clock.CurrentTime >= decayEnd)
                    {
                        nextDecayStart =
                            clock.CurrentTime.AddDays(rnd.Next(20, 35));

                        decayEnd =
                            nextDecayStart.AddDays(rnd.Next(1, 3));
                    }
                }

                int requestCount = rnd.Next(1, 3000);

                for (int i = 0; i < requestCount; i++)
                {
                    string url = rnd.Next(3) switch
                    {
                        0 => "/light",
                        1 => "/medium",
                        _ => "/heavy"
                    };

                    server.ProcessRequest(url);
                }

                sessions.Add(server.SessionCompleted());
            }

            PerformanceReport.Print(sessions);
        }
    }
}
