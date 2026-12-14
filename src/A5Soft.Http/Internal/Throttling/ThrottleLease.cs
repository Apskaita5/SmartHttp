using A5Soft.Http.Diagnostics.Context;
using A5Soft.Http.Diagnostics.Throttling;
using System;
using System.Threading;

namespace A5Soft.Http.Internal
{
    /// <summary>
    /// The permission to send a request, from admission until the request ends. Holds a concurrency slot
    /// of the key and the attempt's cancellation token (the caller's token plus the attempt timeout,
    /// counted from admission). Dispose releases both.
    /// </summary>
    internal sealed class ThrottleLease : IDisposable
    {
        private readonly KeyedHttpThrottle _owner;
        private readonly KeyState _state;
        private readonly CancellationTokenSource _timeout;
        private readonly CancellationToken _callerToken;
        private int _slotHeld = 1;


        public ThrottleLease(KeyedHttpThrottle owner, KeyState state, CancellationTokenSource timeout,
            CancellationToken callerToken, string ruleId, TimeSpan waitTime, HttpThrottleSnapshot snapshot)
        {
            _owner = owner;
            _state = state;
            _timeout = timeout;
            _callerToken = callerToken;
            RuleId = ruleId;
            WaitTime = waitTime;
            Snapshot = snapshot;
        }


        /// <summary>
        /// The token to send the request with: the caller's token plus the attempt timeout.
        /// </summary>
        public CancellationToken Token => _timeout?.Token ?? _callerToken;

        public string Key => _state.Key;

        public string RuleId { get; }

        public TimeSpan WaitTime { get; }

        public HttpThrottleSnapshot Snapshot { get; }


        /// <summary>
        /// Stops the attempt timeout (file forwarding: the transfer is covered by the upload's timeouts).
        /// </summary>
        public void StopTimeout()
        {
            try
            {
                _timeout?.CancelAfter(Timeout.Infinite);
            }
            catch (ObjectDisposedException)
            {
                // the lease has ended
            }
        }

        /// <summary>
        /// Releases the concurrency slot before the lease ends (file forwarding: after the download's headers,
        /// so that a shared key cannot deadlock); the rate was counted at admission.
        /// </summary>
        public void ReleaseSlot()
        {
            if (Interlocked.Exchange(ref _slotHeld, 0) == 1) _owner.Release(_state);
        }

        /// <summary>
        /// Reports the result of the request to the throttle (asks the key's advisor).
        /// </summary>
        public void Complete(HttpAttemptContext attempt)
        {
            _owner.Complete(_state, attempt);
        }

        public void Dispose()
        {
            ReleaseSlot();
            _timeout?.Dispose();
        }
    }
}
