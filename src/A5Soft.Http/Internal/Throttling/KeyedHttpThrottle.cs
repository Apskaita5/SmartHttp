using A5Soft.Http.Diagnostics.Context;
using A5Soft.Http.Diagnostics.Throttling;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace A5Soft.Http.Internal
{
    /// <summary>
    /// The throttle of an <see cref="HttpService"/>: admits requests per key (host, or host and endpoint)
    /// according to the key's rule, the server's instructions (through the key's advisor) and the retry delay.
    /// </summary>
    /// <remarks>
    /// <para>Each key has its own lock, held only for short calculations, never during network activity
    /// and never while calling user code (rule providers, advisors). Admitted requests continue on another
    /// thread (the admission task runs continuations asynchronously). Times are monotonic ticks, so a system
    /// clock change does not affect pauses or rates.</para>
    /// </remarks>
    internal sealed class KeyedHttpThrottle
    {
        private static readonly double TickFrequency = (double)TimeSpan.TicksPerSecond / Stopwatch.Frequency;
        private static readonly IHttpThrottleAdvisor DefaultAdvisor = new ServerSignalsThrottleAdvisor();
        private static readonly long IdleKeyLifetimeTicks = TimeSpan.FromMinutes(10).Ticks;
        private static readonly TimeSpan CleanupInterval = TimeSpan.FromMinutes(1);
        private static readonly long MaxTimerTicks = TimeSpan.FromMilliseconds(int.MaxValue - 1).Ticks;

        private readonly ConcurrentDictionary<string, KeyState> _states =
            new ConcurrentDictionary<string, KeyState>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, IHttpThrottleAdvisor> _advisors =
            new ConcurrentDictionary<string, IHttpThrottleAdvisor>(StringComparer.OrdinalIgnoreCase);
        private readonly Timer _cleanupTimer;
        private volatile IHttpThrottleRuleProvider _rules;
        private long _sequence;
        // created once: no delegate allocation per cancellation registration or wake-up
        private readonly Action<object> _cancelWaiter;
        private readonly TimerCallback _onWake;


        public KeyedHttpThrottle(IHttpThrottleRuleProvider rules, IReadOnlyDictionary<string, IHttpThrottleAdvisor> advisors)
        {
            _rules = rules;
            _cancelWaiter = waiter => Cancel((Waiter)waiter);
            _onWake = OnWake;

            if (null != advisors)
            {
                foreach (var advisor in advisors)
                {
                    if (null != advisor.Value)
                        _advisors[HttpUrlInfo.NormalizeBaseUrl(advisor.Key, nameof(advisors))] = advisor.Value;
                }
            }

            // the timer must not keep the throttle alive: a service no longer used is collected,
            // and the finalizer stops the timer
            _cleanupTimer = new Timer(OnCleanup, new WeakReference<KeyedHttpThrottle>(this),
                CleanupInterval, CleanupInterval);
        }

        ~KeyedHttpThrottle()
        {
            _cleanupTimer?.Dispose();
        }

        private static void OnCleanup(object reference)
        {
            if (((WeakReference<KeyedHttpThrottle>)reference).TryGetTarget(out var throttle))
                throttle.RemoveIdleKeys();
        }


        #region Clock

        public static long Now() => (long)(Stopwatch.GetTimestamp() * TickFrequency);

        public static DateTimeOffset ToUtc(long ticks) => DateTimeOffset.UtcNow + TimeSpan.FromTicks(ticks - Now());

        public static long ToTicks(DateTimeOffset value) => Now() + (value - DateTimeOffset.UtcNow).Ticks;

        #endregion

        #region Configuration

        public void SetRules(IHttpThrottleRuleProvider rules)
        {
            _rules = rules;
        }

        public void SetAdvisor(string baseUrl, IHttpThrottleAdvisor advisor)
        {
            var normalized = HttpUrlInfo.NormalizeBaseUrl(baseUrl, nameof(baseUrl));

            if (null == advisor) _advisors.TryRemove(normalized, out _);
            else _advisors[normalized] = advisor;

            var effective = ResolveAdvisor(normalized);
            foreach (var state in _states.Values)
            {
                if (!string.Equals(state.BaseUrl, normalized, StringComparison.OrdinalIgnoreCase)) continue;
                lock (state.Lock) state.Advisor = effective;
            }
        }

        #endregion

        #region Admission

        /// <summary>
        /// Waits for admission of the request. Returns a lease, or null if the request was rejected
        /// (the attempt's outcome is then <see cref="HttpOutcomeKind.Throttled"/>). Cancellation by the caller
        /// throws <see cref="OperationCanceledException"/>.
        /// </summary>
        public async ValueTask<ThrottleLease> TryAcquireAsync(HttpAttemptContext attempt, CancellationToken ct)
        {
            var rule = _rules?.GetRule(attempt) ?? HttpThrottleRule.Default;      // user code, outside any lock
            var baseUrl = attempt.Url.BaseUrl;
            var key = null == rule.PathTemplate ? baseUrl : baseUrl + " " + rule.PathTemplate;
            var options = attempt.Options;
            var notBeforeTicks = ToTicks(attempt.NotBefore);        // before "now": no delay gives <= now

            KeyState state;
            Waiter waiter = null;
            ThrottleLease lease = null;
            while (true)
            {
                if (!_states.TryGetValue(key, out state)) state = GetOrAddState(key, baseUrl, rule);

                lock (state.Lock)
                {
                    if (state.IsRemoved) continue;                                  // dropped as idle meanwhile

                    var now = Now();
                    if (!ReferenceEquals(state.Rule, rule)) state.ApplyRule(rule, now);
                    state.LastActivityTicks = now;

                    // fast path: nobody waiting, no delay, a free slot - no queue entry, nothing to wait for
                    if (0 == state.Queue.Count && notBeforeTicks <= now)
                    {
                        state.Refill(now);
                        if (state.CanSendNow(now))
                        {
                            state.Admit(now);
                            lease = CreateLease(state, options.AttemptTimeout, ct, now, now);
                            break;
                        }
                    }

                    waiter = new Waiter(state, attempt.Priority, notBeforeTicks, options.MaxThrottleWait,
                        options.ThrottleRejectMode, Interlocked.Increment(ref _sequence), now, ct,
                        options.AttemptTimeout);
                    state.Enqueue(waiter);

                    Pump(state, true);              // admits it if possible, rejects it if it cannot make it
                }

                break;
            }

            if (null == lease)
            {
                // a registration only if there is something to cancel
                if (!waiter.Admission.Task.IsCompleted && ct.CanBeCanceled)
                {
                    using (ct.Register(_cancelWaiter, waiter))
                    {
                        lease = await waiter.Admission.Task.ConfigureAwait(false);
                    }
                }
                else
                {
                    lease = await waiter.Admission.Task.ConfigureAwait(false);
                }

                if (null == lease)
                {
                    attempt.ThrottleRejected(key, waiter.RejectedRuleId, waiter.Rejection, waiter.RejectedSnapshot);
                    return null;
                }
            }

            attempt.ThrottleAdmitted(key, lease.RuleId, lease.WaitTime, lease.Snapshot);
            return lease;
        }

        /// <summary>
        /// A separate method so that the factory's closure is allocated only for a new key, not per request.
        /// </summary>
        private KeyState GetOrAddState(string key, string baseUrl, HttpThrottleRule rule)
        {
            return _states.GetOrAdd(key, k => new KeyState(k, baseUrl, rule, ResolveAdvisor(baseUrl), Now()));
        }

        /// <summary>
        /// Admits whoever can go now, rejects whoever cannot make it, and schedules the next wake-up.
        /// Called under the state's lock on every event that can change the situation; O(queue length).
        /// </summary>
        /// <param name="state">the key state</param>
        /// <param name="checkRejections">whether to check the deadlines of the queued requests: needed when
        /// their estimates can get worse (an arrival, a pause, a lower rate, time passing to a deadline);
        /// not after a release or a cancellation, which can only make them better</param>
        private void Pump(KeyState state, bool checkRejections)
        {
            var now = Now();
            state.Refill(now);

            if (checkRejections) RejectHopeless(state, now);

            // one pass: admit whoever can go, keep the others in order (compacted in place)
            var queue = state.Queue;
            var kept = 0;
            var blocked = false;
            for (var i = 0; i < queue.Count; i++)
            {
                var waiter = queue[i];

                // its retry delay isn't over: skip it, but don't block the ones behind it;
                // once a shared limit is hit, nobody else can go
                if (!blocked && waiter.NotBeforeTicks <= now)
                {
                    if (state.CanSendNow(now))
                    {
                        state.Admit(now);
                        waiter.Admission.TrySetResult(CreateLease(state, waiter.AttemptTimeout, waiter.CallerToken,
                            waiter.EnqueuedTicks, now));
                        continue;
                    }

                    blocked = true;
                }

                queue[kept++] = waiter;
            }

            if (kept < queue.Count) queue.RemoveRange(kept, queue.Count - kept);

            ScheduleWake(state, now);
        }

        private ThrottleLease CreateLease(KeyState state, TimeSpan? attemptTimeout, CancellationToken callerToken,
            long enqueuedTicks, long now)
        {
            CancellationTokenSource timeout = null;
            if (attemptTimeout.HasValue && attemptTimeout.Value > TimeSpan.Zero)
            {
                timeout = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
                timeout.CancelAfter(TimeSpan.FromTicks(Math.Min(attemptTimeout.Value.Ticks, MaxTimerTicks)));
            }

            return new ThrottleLease(this, state, timeout, callerToken, state.Rule.Id,
                TimeSpan.FromTicks(Math.Max(0, now - enqueuedTicks)), state.Snapshot(now));
        }

        private void Cancel(Waiter waiter)
        {
            var state = waiter.State;
            lock (state.Lock)
            {
                if (!state.Queue.Remove(waiter)) return;           // already admitted or rejected

                waiter.Admission.TrySetCanceled(waiter.CallerToken);
                Pump(state, false);
            }
        }

        #endregion

        #region Rejection estimates

        /// <summary>
        /// Rejects the queued requests that cannot be admitted before their deadline. One pass, O(queue length):
        /// the queue positions are counted as it goes, and the kept requests are compacted in place.
        /// </summary>
        private void RejectHopeless(KeyState state, long now)
        {
            var queue = state.Queue;
            var kept = 0;
            var readyAhead = 0;        // kept requests ahead that may go now: they certainly go first

            for (var i = 0; i < queue.Count; i++)
            {
                var waiter = queue[i];

                if (waiter.DeadlineTicks != long.MaxValue)
                {
                    var lowerBound = EstimateLowerBound(state, waiter, readyAhead, now, out var reason);
                    var expected = waiter.Mode == HttpThrottleRejectMode.WhenLikely
                        ? EstimateExpected(state, kept, lowerBound)
                        : (long?)null;

                    if ((expected ?? lowerBound) > waiter.DeadlineTicks)
                    {
                        var estimate = new HttpThrottleEstimate(
                            TimeSpan.FromTicks(Math.Max(0, lowerBound - now)),
                            expected.HasValue ? TimeSpan.FromTicks(Math.Max(0, expected.Value - now)) : (TimeSpan?)null,
                            reason,
                            TimeSpan.FromTicks(Math.Max(0, now - waiter.EnqueuedTicks)));
                        waiter.Reject(estimate, state.Rule.Id, state.Snapshot(now));
                        continue;      // not kept
                    }
                }

                if (waiter.NotBeforeTicks <= now) readyAhead++;
                queue[kept++] = waiter;
            }

            if (kept < queue.Count) queue.RemoveRange(kept, queue.Count - kept);
        }

        /// <summary>
        /// The earliest moment the waiter could be admitted: from the pause, the spacing and the rate only
        /// (concurrency slots could free up at any moment), counting only the requests ahead of it that may go
        /// now (they certainly go first), so the bound is certain.
        /// </summary>
        private static long EstimateLowerBound(KeyState state, Waiter waiter, int readyAhead, long now,
            out string reason)
        {
            var start = Math.Max(now, waiter.NotBeforeTicks);
            reason = "concurrency: all request slots of the key are in use";

            if (state.PausedUntilTicks > start)
            {
                start = state.PausedUntilTicks;
                reason = "pause: the key is paused (server instruction or advisor)";
            }

            var position = readyAhead + 1;

            var gap = state.Rule.MinInterval.Ticks;
            if (gap > 0)
            {
                var earliest = (state.HasSent ? state.LastSendTicks : now - gap) + position * gap;
                if (earliest > start)
                {
                    start = earliest;
                    reason = "spacing: the minimum interval between requests";
                }
            }

            var rate = state.EffectiveRate(now);
            if (rate.HasValue)
            {
                var tokensAtStart = Math.Min(state.Capacity(now),
                    state.Tokens + (start - state.LastRefillTicks) / (double)TimeSpan.TicksPerSecond * rate.Value);
                var missing = position - tokensAtStart;
                if (missing > 1e-9)
                {
                    start += (long)Math.Ceiling(missing / rate.Value * TimeSpan.TicksPerSecond);
                    reason = "rate: the request rate of the key";
                }
            }

            return start;
        }

        /// <summary>
        /// The lower bound plus the expected wait for a concurrency slot, from the average duration of
        /// recent requests; <paramref name="ahead"/> - the number of requests ahead of it in the queue.
        /// </summary>
        private static long EstimateExpected(KeyState state, int ahead, long lowerBound)
        {
            var max = state.Rule.MaxConcurrency;
            if (!max.HasValue || state.AverageDurationMs <= 0) return lowerBound;

            var needingSlot = state.InFlight + ahead;
            var waves = Math.Ceiling(Math.Max(0, needingSlot - max.Value + 1) / (double)max.Value);
            return lowerBound + (long)(waves * state.AverageDurationMs * TimeSpan.TicksPerMillisecond);
        }

        #endregion

        #region Wake-up timer

        private void ScheduleWake(KeyState state, long now)
        {
            if (state.Queue.Count < 1)
            {
                state.CancelWake(false);
                return;
            }

            var next = long.MaxValue;

            void Consider(long ticks)
            {
                if (ticks > now && ticks < next) next = ticks;
            }

            Consider(state.PausedUntilTicks);

            var rate = state.EffectiveRate(now);
            if (rate.HasValue && state.Tokens < 1)
                Consider(now + (long)Math.Ceiling((1 - state.Tokens) / rate.Value * TimeSpan.TicksPerSecond));

            if (state.Rule.MinInterval > TimeSpan.Zero && state.HasSent)
                Consider(state.LastSendTicks + state.Rule.MinInterval.Ticks);

            if (state.TemporaryRate.HasValue) Consider(state.TemporaryRateUntilTicks);

            foreach (var waiter in state.Queue)
            {
                Consider(waiter.NotBeforeTicks);
                if (waiter.DeadlineTicks != long.MaxValue) Consider(waiter.DeadlineTicks + 1);
            }

            if (next == long.MaxValue) state.CancelWake(false);
            else state.ScheduleWake(Math.Min(next - now, MaxTimerTicks), _onWake);
        }

        private void OnWake(object stateObject)
        {
            try
            {
                var state = (KeyState)stateObject;
                lock (state.Lock)
                {
                    if (!state.IsRemoved) Pump(state, true);      // deadlines are checked when they pass
                }
            }
            catch (Exception ex)
            {
                Trace.TraceError($"A5Soft.Http throttle wake-up failed: {ex}");
            }
        }

        #endregion

        #region Lease callbacks

        public void Release(KeyState state)
        {
            lock (state.Lock)
            {
                state.InFlight = Math.Max(0, state.InFlight - 1);
                state.LastActivityTicks = Now();
                Pump(state, false);
            }
        }

        /// <summary>
        /// Asks the key's advisor about the request's result and applies the advice.
        /// </summary>
        public void Complete(KeyState state, HttpAttemptContext attempt)
        {
            var outcome = attempt?.Outcome;
            if (null == outcome || !(outcome.IsSuccess || outcome.BlamesServer)) return;

            HttpThrottleSnapshot snapshot;
            IHttpThrottleAdvisor advisor;
            lock (state.Lock)
            {
                if (outcome.IsSuccess && attempt.Duration.HasValue)
                {
                    var durationMs = attempt.Duration.Value.TotalMilliseconds;
                    state.AverageDurationMs = state.AverageDurationMs <= 0
                        ? durationMs
                        : 0.8 * state.AverageDurationMs + 0.2 * durationMs;
                }

                snapshot = state.Snapshot(Now());
                advisor = state.Advisor ?? DefaultAdvisor;
            }

            HttpThrottleAdvice advice;
            try
            {
                advice = advisor.Advise(attempt, snapshot);                       // user code, outside any lock
            }
            catch (Exception ex)
            {
                Trace.TraceError($"A5Soft.Http throttle advisor failed: {ex}");
                return;
            }

            if (null == advice || advice.IsNone) return;

            lock (state.Lock)
            {
                var now = Now();

                if (advice.PauseFor.HasValue)
                {
                    var until = now + Math.Min(advice.PauseFor.Value.Ticks, long.MaxValue - now);
                    if (until > state.PausedUntilTicks) state.PausedUntilTicks = until;
                }

                if (advice.RatePerSecond.HasValue)
                    state.SetTemporaryRate(advice.RatePerSecond.Value, advice.RateValidFor, now);

                state.LastActivityTicks = now;
                Pump(state, true);        // a pause or a lower rate can make queued requests miss their deadline
            }
        }

        /// <summary>
        /// The time left of the key's pause, if any.
        /// </summary>
        public TimeSpan? GetRemainingPause(string key)
        {
            if (string.IsNullOrEmpty(key) || !_states.TryGetValue(key, out var state)) return null;

            lock (state.Lock)
            {
                var remaining = state.PausedUntilTicks - Now();
                return remaining > 0 ? TimeSpan.FromTicks(remaining) : (TimeSpan?)null;
            }
        }

        #endregion

        #region Cleanup

        private IHttpThrottleAdvisor ResolveAdvisor(string baseUrl)
        {
            return _advisors.TryGetValue(baseUrl ?? string.Empty, out var advisor) ? advisor : DefaultAdvisor;
        }

        /// <summary>
        /// Drops keys that have been idle (no queue, nothing in flight, no pause) for 10 minutes,
        /// so the state dictionary cannot grow without limit.
        /// </summary>
        private void RemoveIdleKeys()
        {
            try
            {
                var now = Now();
                foreach (var pair in _states)
                {
                    var state = pair.Value;
                    lock (state.Lock)
                    {
                        if (state.Queue.Count > 0 || state.InFlight > 0 || state.PausedUntilTicks > now
                            || now - state.LastActivityTicks < IdleKeyLifetimeTicks) continue;

                        state.IsRemoved = true;
                        state.CancelWake(true);
                        ((ICollection<KeyValuePair<string, KeyState>>)_states).Remove(pair);
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.TraceError($"A5Soft.Http throttle cleanup failed: {ex}");
            }
        }

        #endregion
    }
}
