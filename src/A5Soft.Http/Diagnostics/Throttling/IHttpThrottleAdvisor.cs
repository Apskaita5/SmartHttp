using A5Soft.Http.Diagnostics.Context;

namespace A5Soft.Http.Diagnostics.Throttling
{
    /// <summary>
    /// Reacts to the result of a request by adjusting its throttle key right away (pause, temporary rate).
    /// Registered per host for problematic servers (see <see cref="HttpService.ConfigureThrottleAdvisor"/>);
    /// all other hosts use <see cref="ServerSignalsThrottleAdvisor"/>.
    /// </summary>
    /// <remarks>
    /// <para>Called for successes and for failures the server is responsible for
    /// (<see cref="HttpOutcome.BlamesServer"/>), outside any lock, from many threads: an implementation must be
    /// thread safe and fast. An exception is written to <see cref="System.Diagnostics.Trace"/> and ignored.</para>
    /// </remarks>
    public interface IHttpThrottleAdvisor
    {
        /// <summary>
        /// Gets the adjustment of the throttle key for the request's result.
        /// </summary>
        /// <param name="attempt">the completed request (before the retry decision)</param>
        /// <param name="keyState">the current state of the request's throttle key</param>
        /// <returns>the adjustment, or <see cref="HttpThrottleAdvice.None"/> (or null)</returns>
        HttpThrottleAdvice Advise(HttpAttemptContext attempt, HttpThrottleSnapshot keyState);
    }
}
