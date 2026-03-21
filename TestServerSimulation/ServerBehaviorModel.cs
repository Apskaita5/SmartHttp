using System;

namespace TestServerSimulation
{
    public class ServerBehaviorModel
    {
        private readonly Random _rnd = new Random();

        private readonly double _baseServerErrorRate;

        private readonly RateLimitModel _rateLimit;
        private readonly AdaptiveThrottle _throttle;
        private readonly FailureBurstModel _burst;

        public bool SevereDecayActive { get; private set; }

        public ServerBehaviorModel(
            double serverErrorRate,
            RateLimitModel rateLimit,
            AdaptiveThrottle throttle,
            FailureBurstModel burst)
        {
            _baseServerErrorRate = serverErrorRate;
            _rateLimit = rateLimit;
            _throttle = throttle;
            _burst = burst;
        }

        public void SetSevereDecay(bool active)
        {
            SevereDecayActive = active;
        }

        public void Update(DateTime now, int queueDelay)
        {
            _rateLimit.Update(now);
            _burst.Update(now);
            _throttle.Update(queueDelay);
        }

        public int GenerateStatusCode(int queueDelay)
        {
            if (_throttle.ShouldThrottle(queueDelay))
                return 429;

            double multiplier = 1;

            if (SevereDecayActive)
                multiplier *= _rnd.Next(10, 100);

            multiplier *= _burst.Multiplier;

            if (_rnd.NextDouble() < _baseServerErrorRate * multiplier)
            {
                int[] errors = { 500, 502, 503, 504 };
                return errors[_rnd.Next(errors.Length)];
            }

            return 200;
        }

        public int GenerateDuration()
        {
            double x = Math.Pow(_rnd.NextDouble(), 3);
            return (int)(80 + x * (5000 - 80));
        }
    }
}
