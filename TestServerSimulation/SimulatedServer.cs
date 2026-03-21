using System;

namespace TestServerSimulation
{
    public class SimulatedServer
    {
        private readonly IDelayProvider _delayProvider;
        private readonly ServerBehaviorModel _behavior;
        private readonly SimulationClock _clock;
        private readonly ServerQueue _queue;

        private SessionStats _current;

        public int MaxRetries { get; }

        public SimulatedServer(
            IDelayProvider delayProvider,
            ServerBehaviorModel behavior,
            SimulationClock clock,
            ServerQueue queue,
            int maxRetries)
        {
            _delayProvider = delayProvider;
            _behavior = behavior;
            _clock = clock;
            _queue = queue;
            MaxRetries = maxRetries;

            _current = NewSession();
        }

        private SessionStats NewSession()
        {
            return new SessionStats
            {
                SessionStart = _clock.CurrentTime,
                SevereDecay = _behavior.SevereDecayActive
            };
        }

        public SessionStats SessionCompleted()
        {
            var stats = _current;

            stats.MeanAttempts =
                stats.IndividualRequests /
                (double)Math.Max(1, stats.ProcessRequests);

            stats.RetrySuccessRate =
                stats.SuccessfulRetries /
                (double)Math.Max(1, stats.TotalRetries);

            stats.LatencyInflation =
                stats.TotalDurationMs /
                (double)(stats.ProcessRequests * 500);

            stats.RetryAmplification =
                stats.IndividualRequests /
                (double)Math.Max(1, stats.ProcessRequests);

            stats.MeanQueueDelay =
                stats.TotalQueueDelayMs /
                (double)Math.Max(1, stats.QueueEvents);

            stats.QueueAmplification =
                stats.TotalQueueDelayMs /
                (double)Math.Max(1, stats.TotalRetries);

            stats.Compliance429 =
                stats.DelayAfter429Ms /
                (double)Math.Max(1, stats.Retry429Count);

            stats.OutageSurvivalScore =
                stats.SuccessDuringDecay /
                (double)Math.Max(1, stats.RequestsDuringDecay);

            stats.Print();

            var elapsed = _clock.CurrentTime - stats.SessionStart;

            var wait = TimeSpan.FromHours(3) - elapsed;

            if (wait > TimeSpan.Zero)
                _clock.Advance(wait);

            _current = NewSession();

            return stats;
        }

        public void ProcessRequest(string url)
        {
            _current.ProcessRequests++;

            bool success = false;
            bool first429 = false;

            for (int attempt = 1; attempt <= MaxRetries; attempt++)
            {
                int duration = _behavior.GenerateDuration();

                int queueDelay = _queue.Enqueue(_clock.CurrentTime, duration);

                _behavior.Update(_clock.CurrentTime, queueDelay);

                _current.TotalQueueDelayMs += queueDelay;
                _current.QueueEvents++;

                _clock.AdvanceMilliseconds(queueDelay);

                int status = _behavior.GenerateStatusCode(queueDelay);

                _current.IndividualRequests++;

                _clock.AdvanceMilliseconds(duration);
                _current.TotalDurationMs += duration + queueDelay;

                if (_behavior.SevereDecayActive)
                {
                    _current.RequestsDuringDecay++;

                    if (status == 200)
                        _current.SuccessDuringDecay++;
                }

                if (status == 200)
                {
                    if (attempt > 1)
                        _current.SuccessfulRetries++;

                    success = true;

                    _delayProvider.RegisterSuccess(url, attempt, duration);

                    break;
                }
                else
                {
                    _current.IndividualFailures++;

                    if (attempt > 1)
                        _current.TotalRetries++;

                    if (status == 429)
                    {
                        first429 = true;
                        _current.Retry429Count++;
                    }

                    _delayProvider.RegisterFailure(url, attempt, status, duration);

                    if (attempt < MaxRetries)
                    {
                        int delay = _delayProvider.GetRetryDelay(url, attempt);

                        if (first429)
                            _current.DelayAfter429Ms += delay;

                        _clock.AdvanceMilliseconds(delay);

                        _current.TotalDurationMs += delay;
                    }
                }
            }

            if (!success)
                _current.FailedRequests++;

            _clock.AdvanceMilliseconds(50);

            _current.TotalDurationMs += 50;
        }
    }
}
