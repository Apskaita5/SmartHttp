namespace TestServerSimulation
{
    public class FixedDelayProvider : IDelayProvider
    {
        public int GetRetryDelay(string url, int attemptCount)
        {
            return System.Math.Min(2000 * attemptCount, 10000);
        }

        public void RegisterFailure(string url, int attemptCount, int httpStatus, int requestDuration)
        {
        }

        public void RegisterSuccess(string url, int attemptCount, int requestDuration)
        {
        }
    }
}
