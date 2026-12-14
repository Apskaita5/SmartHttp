using A5Soft.Http.Diagnostics.Throttling;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace A5Soft.Http.Internal
{
    /// <summary>
    /// A request waiting for throttle admission. All fields except the admission task are accessed
    /// under the lock of the key state.
    /// </summary>
    internal sealed class Waiter
    {
        public Waiter(KeyState state, HttpRequestPriority priority, long notBeforeTicks, TimeSpan? maxWait,
            HttpThrottleRejectMode mode, long sequence, long enqueuedTicks, CancellationToken callerToken,
            TimeSpan? attemptTimeout)
        {
            State = state;
            Priority = priority;
            NotBeforeTicks = notBeforeTicks;
            DeadlineTicks = GetDeadline(notBeforeTicks, maxWait);
            Mode = mode;
            Sequence = sequence;
            EnqueuedTicks = enqueuedTicks;
            CallerToken = callerToken;
            AttemptTimeout = attemptTimeout;
        }


        public KeyState State { get; }

        public HttpRequestPriority Priority { get; }

        /// <summary>
        /// Not to be admitted before this time (the retry delay).
        /// </summary>
        public long NotBeforeTicks { get; }

        /// <summary>
        /// NotBefore + the maximum throttle wait; long.MaxValue - no limit.
        /// </summary>
        public long DeadlineTicks { get; }

        public HttpThrottleRejectMode Mode { get; }

        /// <summary>
        /// The arrival order (ties of priority are admitted in arrival order).
        /// </summary>
        public long Sequence { get; }

        public long EnqueuedTicks { get; }

        public CancellationToken CallerToken { get; }

        public TimeSpan? AttemptTimeout { get; }

        /// <summary>
        /// Completed with a lease on admission, with null on rejection, cancelled on cancellation.
        /// Continuations run asynchronously, so they never run inside the key's lock.
        /// </summary>
        public TaskCompletionSource<ThrottleLease> Admission { get; } =
            new TaskCompletionSource<ThrottleLease>(TaskCreationOptions.RunContinuationsAsynchronously);

        public HttpThrottleEstimate Rejection { get; private set; }

        public string RejectedRuleId { get; private set; }

        public HttpThrottleSnapshot RejectedSnapshot { get; private set; }


        public void Reject(HttpThrottleEstimate estimate, string ruleId, HttpThrottleSnapshot snapshot)
        {
            Rejection = estimate;
            RejectedRuleId = ruleId;
            RejectedSnapshot = snapshot;
            Admission.TrySetResult(null);
        }


        private static long GetDeadline(long notBeforeTicks, TimeSpan? maxWait)
        {
            if (!maxWait.HasValue) return long.MaxValue;

            var wait = Math.Max(0, maxWait.Value.Ticks);
            return notBeforeTicks > long.MaxValue - wait ? long.MaxValue : notBeforeTicks + wait;
        }
    }
}
