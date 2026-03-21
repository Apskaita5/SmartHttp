using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace TestServerSimulation
{
    public class SessionStats
    {
        public DateTime SessionStart;

        public int ProcessRequests;
        public int FailedRequests;

        public int IndividualRequests;
        public int IndividualFailures;

        public long TotalDurationMs;

        public bool SevereDecay;

        public int TotalRetries;
        public int SuccessfulRetries;

        public long TotalQueueDelayMs;
        public int QueueEvents;

        public int Retry429Count;
        public long DelayAfter429Ms;

        public int RequestsDuringDecay;
        public int SuccessDuringDecay;

        public double RetrySuccessRate;
        public double MeanAttempts;
        public double LatencyInflation;

        public double RetryAmplification;
        public double MeanQueueDelay;
        public double QueueAmplification;

        public double Compliance429;
        public double OutageSurvivalScore;

        public void Print()
        {
            Console.WriteLine(
                $"{SessionStart:yyyy-MM-dd HH:mm} | " +
                $"Req={ProcessRequests} | " +
                $"Fail={FailedRequests} | " +
                $"Calls={IndividualRequests} | " +
                $"Ampl={RetryAmplification:F2} | " +
                $"MeanAtt={MeanAttempts:F2} | " +
                $"Queue={MeanQueueDelay:F1}ms | " +
                $"Infl={LatencyInflation:F2} | " +
                $"429Delay={Compliance429:F0}ms | " +
                $"Survival={OutageSurvivalScore:P2}");
        }
    }
}
