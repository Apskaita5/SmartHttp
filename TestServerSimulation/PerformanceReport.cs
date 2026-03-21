using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace TestServerSimulation
{
    public static class PerformanceReport
    {
        public static void Print(List<SessionStats> sessions)
        {
            Console.WriteLine();
            Console.WriteLine("=== PERFORMANCE SUMMARY ===");

            Console.WriteLine($"Total sessions: {sessions.Count}");

            Console.WriteLine(
                $"Retry amplification avg: {sessions.Average(x => x.RetryAmplification):F2}");

            Console.WriteLine(
                $"Mean queue delay: {sessions.Average(x => x.MeanQueueDelay):F1} ms");

            Console.WriteLine(
                $"Latency inflation: {sessions.Average(x => x.LatencyInflation):F2}");

            Console.WriteLine(
                $"Retry success rate: {sessions.Average(x => x.RetrySuccessRate):P2}");

            Console.WriteLine(
                $"429 compliance delay: {sessions.Average(x => x.Compliance429):F0} ms");

            Console.WriteLine(
                $"Outage survival score: {sessions.Average(x => x.OutageSurvivalScore):P2}");
        }
    }
}
