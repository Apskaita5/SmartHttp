using A5Soft.Http.Diagnostics.Throttling;
using System;
using System.Collections.Generic;
using System.Threading;

namespace A5Soft.Http.Internal
{
    /// <summary>
    /// The state of a throttle key. All members are accessed under <see cref="Lock"/>.
    /// Times are monotonic ticks (see <see cref="KeyedHttpThrottle.Now"/>).
    /// </summary>
    internal sealed class KeyState
    {
        private const double TokenEpsilon = 1e-9;


        public KeyState(string key, string baseUrl, HttpThrottleRule rule, IHttpThrottleAdvisor advisor, long now)
        {
            Key = key;
            BaseUrl = baseUrl;
            Rule = rule;
            Advisor = advisor;
            LastRefillTicks = now;
            LastActivityTicks = now;
            Tokens = Capacity(now);
        }


        public readonly object Lock = new object();

        public string Key { get; }

        public string BaseUrl { get; }

        public HttpThrottleRule Rule { get; private set; }

        public IHttpThrottleAdvisor Advisor { get; set; }

        /// <summary>
        /// Set when an idle key is dropped; a request that got the state just before must take a new one.
        /// </summary>
        public bool IsRemoved { get; set; }

        // rate (token bucket)
        public double Tokens { get; set; }
        public long LastRefillTicks { get; private set; }
        public double? TemporaryRate { get; private set; }
        public long TemporaryRateUntilTicks { get; private set; }

        // spacing, pause, concurrency
        public bool HasSent { get; private set; }
        public long LastSendTicks { get; private set; }
        public long PausedUntilTicks { get; set; }
        public int InFlight { get; set; }

        // queue, ordered by priority, then arrival
        public List<Waiter> Queue { get; } = new List<Waiter>();

        public double AverageDurationMs { get; set; }
        public long LastActivityTicks { get; set; }

        private Timer WakeTimer { get; set; }
        private bool _wakeScheduled;


        /// <summary>
        /// The rate currently enforced: the rule's rate, lowered by a temporary rate while it applies.
        /// </summary>
        public double? EffectiveRate(long now)
        {
            var rate = Rule.RatePerSecond;
            if (TemporaryRate.HasValue && now < TemporaryRateUntilTicks)
                rate = rate.HasValue ? Math.Min(rate.Value, TemporaryRate.Value) : TemporaryRate.Value;
            return rate;
        }

        public double Capacity(long now)
        {
            return CapacityForRate(EffectiveRate(now));
        }

        private double CapacityForRate(double? rate)
        {
            if (!rate.HasValue) return 1;
            return Rule.Burst ?? Math.Max(1, Math.Ceiling(rate.Value));
        }

        public void Refill(long now)
        {
            var rate = EffectiveRate(now);
            var capacity = CapacityForRate(rate);

            if (rate.HasValue && now > LastRefillTicks)
            {
                var elapsedSeconds = (now - LastRefillTicks) / (double)TimeSpan.TicksPerSecond;
                Tokens = Math.Min(capacity, Tokens + elapsedSeconds * rate.Value);
            }
            else if (!rate.HasValue)
            {
                Tokens = capacity;
            }

            LastRefillTicks = now;
        }

        public void ApplyRule(HttpThrottleRule rule, long now)
        {
            Refill(now);
            Rule = rule;
            Tokens = Math.Min(Tokens, Capacity(now));
        }

        public void SetTemporaryRate(double rate, TimeSpan? validFor, long now)
        {
            Refill(now);
            TemporaryRate = rate;
            TemporaryRateUntilTicks = validFor.HasValue ? now + validFor.Value.Ticks : long.MaxValue;
            Tokens = Math.Min(Tokens, Capacity(now));
        }

        public bool CanSendNow(long now)
        {
            if (now < PausedUntilTicks) return false;
            if (Rule.MaxConcurrency.HasValue && InFlight >= Rule.MaxConcurrency.Value) return false;
            if (EffectiveRate(now).HasValue && Tokens < 1 - TokenEpsilon) return false;
            if (Rule.MinInterval > TimeSpan.Zero && HasSent && now < LastSendTicks + Rule.MinInterval.Ticks)
                return false;
            return true;
        }

        public void Admit(long now)
        {
            if (EffectiveRate(now).HasValue) Tokens = Math.Max(0, Tokens - 1);
            InFlight++;
            HasSent = true;
            LastSendTicks = now;
            LastActivityTicks = now;
        }

        public bool TryAdmit(long now)
        {
            if (now < PausedUntilTicks) return false;
            if (Rule.MaxConcurrency.HasValue && InFlight >= Rule.MaxConcurrency.Value) return false;
            if (Rule.MinInterval > TimeSpan.Zero && HasSent && now < LastSendTicks + Rule.MinInterval.Ticks)
                return false;

            var effectiveRate = EffectiveRate(now);
            if (effectiveRate.HasValue && Tokens < 1 - TokenEpsilon) return false;

            if (effectiveRate.HasValue) Tokens = Math.Max(0, Tokens - 1);
            InFlight++;
            HasSent = true;
            LastSendTicks = now;
            LastActivityTicks = now;

            return true;
        }

        public void Enqueue(Waiter waiter)
        {
            // ordered by priority, then arrival; the sequence only grows under the lock,
            // so the newest goes after everyone of the same or a better priority
            var index = Queue.Count;
            while (index > 0 && Queue[index - 1].Priority > waiter.Priority) index--;
            Queue.Insert(index, waiter);
        }

        public HttpThrottleSnapshot Snapshot(long now)
        {
            return new HttpThrottleSnapshot(Key, Rule, InFlight, Queue.Count, EffectiveRate(now),
                PausedUntilTicks > now ? KeyedHttpThrottle.ToUtc(PausedUntilTicks) : (DateTimeOffset?)null,
                AverageDurationMs);
        }

        public void ScheduleWake(long delayTicks, TimerCallback callback)
        {
            var dueMs = Math.Max(1, Math.Ceiling(delayTicks / (double)TimeSpan.TicksPerMillisecond));
            var due = TimeSpan.FromMilliseconds(Math.Min(dueMs, int.MaxValue - 1));

            if (null == WakeTimer) WakeTimer = new Timer(callback, this, due, Timeout.InfiniteTimeSpan);
            else WakeTimer.Change(due, Timeout.InfiniteTimeSpan);

            _wakeScheduled = true;
        }

        public void CancelWake(bool dispose)
        {
            if (null == WakeTimer) return;

            if (dispose)
            {
                WakeTimer.Dispose();
                WakeTimer = null;
            }
            else if (_wakeScheduled)
            {
                WakeTimer.Change(Timeout.Infinite, Timeout.Infinite);
            }

            _wakeScheduled = false;
        }
    }
}
