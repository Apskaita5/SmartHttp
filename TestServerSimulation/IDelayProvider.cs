using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace TestServerSimulation
{
    public interface IDelayProvider
    {
        int GetRetryDelay(string url, int attemptCount);

        void RegisterFailure(
            string url,
            int attemptCount,
            int httpStatus,
            int requestDuration);

        void RegisterSuccess(
            string url,
            int attemptCount,
            int requestDuration);
    }
}
