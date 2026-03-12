using A5Soft.SmartHttp.Options;
using A5Soft.SmartHttp.Persistence;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using System.Threading;

namespace A5Soft.SmartHttp
{
    /// <summary>
    /// Orchestrates the full lifecycle of persisting and restoring retry policy state.
    /// <para>
    /// The manager sits between the live policy components
    /// (<see cref="RetryStatistics"/>,
    /// <see cref="AdaptiveLearner"/>, and
    /// <see cref="CircuitBreaker"/>) and the chosen storage backend
    /// (<see cref="IStatePersister"/>). It decouples the policy components from
    /// persistence concerns: neither the learner nor the circuit-breaker need to
    /// know anything about storage formats or timers.
    /// </para>
    /// <para>
    /// <b>Intended lifecycle:</b>
    /// <list type="number">
    ///   <item>
    ///     Call <see cref="InitializeAsync"/> once at application startup. This
    ///     loads any existing persisted state, applies it to the live components
    ///     via the <c>stateApplier</c> callback, and starts the background save timer.
    ///   </item>
    ///   <item>
    ///     The background timer fires every <see cref="PersistenceOptions.SaveInterval"/>
    ///     and calls <see cref="IStatePersister.SaveAsync"/> automatically.
    ///   </item>
    ///   <item>
    ///     On graceful shutdown, either call <see cref="FlushAsync"/> explicitly or
    ///     simply <c>await</c>-dispose the policy (which calls
    ///     <see cref="DisposeAsync"/> and performs a final flush internally).
    ///   </item>
    /// </list>
    /// </para>
    /// </summary>
    public sealed class PersistenceManager : IAsyncDisposable
    {
        /// <summary>
        /// The storage backend to which state is saved and from which it is loaded.
        /// Injected at construction time; may be <see cref="JsonFileStatePersister"/>
        /// or <see cref="SqliteStatePersister"/> (or a custom implementation).
        /// </summary>
        private readonly IStatePersister _persister;

        /// <summary>
        /// Tuning options controlling save interval and maximum acceptable state age.
        /// Defaulted to <see cref="PersistenceOptions"/> if not provided.
        /// </summary>
        private readonly PersistenceOptions _options;

        /// <summary>
        /// Delegate that captures a full snapshot of the current runtime state from
        /// all live policy components and packages it into a <see cref="RetryPolicyState"/>
        /// ready for serialisation. Called once per save cycle.
        /// Provided by <see cref="AdaptiveRetry.AdaptiveRetryPolicy"/> which has
        /// direct access to all three subsystem instances.
        /// </summary>
        private readonly Func<RetryPolicyState> _stateFactory;

        /// <summary>
        /// Delegate that receives a previously persisted <see cref="RetryPolicyState"/>
        /// and restores its contents into the live policy components.
        /// Called exactly once during <see cref="InitializeAsync"/> when a valid
        /// (non-stale) snapshot is found in storage.
        /// </summary>
        private readonly Action<RetryPolicyState> _stateApplier;

        /// <summary>
        /// Background <see cref="System.Threading.Timer"/> that triggers periodic
        /// saves. Created in <see cref="StartBackgroundTimer"/> and disposed in
        /// <see cref="DisposeAsync"/>. <see langword="null"/> before
        /// <see cref="InitializeAsync"/> is called.
        /// </summary>
        private Timer? _timer;

        /// <summary>
        /// Binary semaphore (initial count 1) that serialises concurrent access to
        /// <see cref="IStatePersister.SaveAsync"/>. Prevents a background timer
        /// tick from overlapping with an in-progress manual <see cref="FlushAsync"/>
        /// call, which could result in two simultaneous writes to the same file or
        /// database row. A non-blocking <c>WaitAsync(0)</c> is used by
        /// <see cref="BackgroundSaveAsync"/> so that overlapping ticks are skipped
        /// rather than queued.
        /// </summary>
        private readonly SemaphoreSlim _saveLock = new SemaphoreSlim(1, 1);

        /// <summary>
        /// Set to <see langword="true"/> by <see cref="DisposeAsync"/> to prevent
        /// re-entrant disposal and to cause any in-progress background save callback
        /// to exit early.
        /// </summary>
        private bool _disposed;

        /// <summary>
        /// Total number of successful save operations performed by this manager since
        /// it was created. Incremented by both background saves and explicit
        /// <see cref="FlushAsync"/> calls. Useful for monitoring and testing.
        /// </summary>
        public long SaveCount { get; private set; }

        /// <summary>
        /// UTC timestamp of the most recent successful save, or <see langword="null"/>
        /// if no save has yet been completed in this session.
        /// Populated from <see cref="RetryPolicyState.SavedAt"/> after each write.
        /// </summary>
        public DateTimeOffset? LastSavedAt { get; private set; }

        /// <summary>
        /// Initialises a new <see cref="PersistenceManager"/>.
        /// </summary>
        /// <param name="persister">
        /// Storage backend to use for saving and loading state.
        /// </param>
        /// <param name="stateFactory">
        /// Delegate invoked on every save cycle to obtain a fresh snapshot of the
        /// current policy state. Must be thread-safe as it may be called from the
        /// background timer thread.
        /// </param>
        /// <param name="stateApplier">
        /// Delegate invoked once during <see cref="InitializeAsync"/> to restore a
        /// previously persisted snapshot into the live policy components.
        /// </param>
        /// <param name="options">
        /// Optional tuning parameters. Defaults to a 30-second save interval and a
        /// 24-hour maximum state age if not supplied.
        /// </param>
        public PersistenceManager(
            IStatePersister persister,
            Func<RetryPolicyState> stateFactory,
            Action<RetryPolicyState> stateApplier,
            PersistenceOptions? options = null)
        {
            _persister = persister;
            _stateFactory = stateFactory;
            _stateApplier = stateApplier;
            _options = options ?? new PersistenceOptions();
        }

        /// <summary>
        /// Loads any existing persisted state and, if valid, restores it into the
        /// live policy components. Then starts the background periodic save timer.
        /// <para>
        /// Must be called once at application startup <em>before</em> the first
        /// request is processed. Calling it more than once per instance is safe
        /// but will result in multiple overlapping background timers.
        /// </para>
        /// <para>
        /// If the persisted state is older than <see cref="PersistenceOptions.MaxStateAge"/>
        /// it is discarded and the policy starts fresh. This prevents the learner from
        /// inheriting EMA values trained on traffic patterns that are no longer relevant.
        /// </para>
        /// </summary>
        /// <param name="ct">
        /// Token used to cancel the load operation. Does not affect the background
        /// timer that is started after the load completes.
        /// </param>
        public async Task InitializeAsync(CancellationToken ct = default)
        {
            var loaded = await _persister.LoadAsync(ct);

            if (null != loaded)
            {
                var age = DateTimeOffset.UtcNow - loaded.SavedAt;

                if (age > _options.MaxStateAge)
                {
                    Console.WriteLine(
                        $"[Persistence] Discarding stale state (age={age.TotalHours:F1}h, " +
                        $"max={_options.MaxStateAge.TotalHours:F1}h). Starting fresh.");
                }
                else
                {
                    Console.WriteLine(
                        $"[Persistence] Restoring state saved at {loaded.SavedAt:u} " +
                        $"(age={age.TotalMinutes:F1}m). " +
                        $"Stats: {loaded.Statistics.TotalRequests} total requests, " +
                        $"EMA buckets: {loaded.Learner.SuccessEma.Count} success / " +
                        $"{loaded.Learner.FailureEma.Count} failure, " +
                        $"Observations: {loaded.Learner.Observations.Count}.");

                    _stateApplier(loaded);
                }
            }
            else
            {
                Console.WriteLine("[Persistence] No existing state found. Starting fresh.");
            }

            StartBackgroundTimer();
        }

        /// <summary>
        /// Immediately captures the current state via <see cref="_stateFactory"/> and
        /// persists it to storage. Thread-safe: concurrent calls are serialised so
        /// that only one write is in-flight at any time.
        /// <para>
        /// Call this explicitly before a rolling deploy or when you want a guaranteed
        /// checkpoint beyond the periodic background saves.
        /// </para>
        /// </summary>
        /// <param name="ct">Token used to cancel the flush operation.</param>
        public async Task FlushAsync(CancellationToken ct = default)
        {
            await _saveLock.WaitAsync(ct);
            try
            {
                var state = _stateFactory();
                await _persister.SaveAsync(state, ct);
                SaveCount++;
                LastSavedAt = state.SavedAt;
                Console.WriteLine(
                    $"[Persistence] State saved (save #{SaveCount}, " +
                    $"observations: {state.Learner.Observations.Count}).");
            }
            finally
            {
                _saveLock.Release();
            }
        }

        /// <summary>
        /// Creates and arms the background <see cref="System.Threading.Timer"/> that
        /// triggers a periodic save every <see cref="PersistenceOptions.SaveInterval"/>.
        /// The first tick is also delayed by <see cref="PersistenceOptions.SaveInterval"/>
        /// so there is no immediate save right after <see cref="InitializeAsync"/>.
        /// </summary>
        private void StartBackgroundTimer()
        {
            _timer = new Timer(
                callback: _ => _ = BackgroundSaveAsync(),
                state: null,
                dueTime: _options.SaveInterval,
                period: _options.SaveInterval);
        }

        /// <summary>
        /// Timer callback that performs a best-effort periodic save.
        /// Uses a non-blocking semaphore acquire (<c>WaitAsync(0)</c>) so that if a
        /// manual <see cref="FlushAsync"/> is already in progress the tick is silently
        /// skipped rather than queued — this prevents save operations from piling up
        /// if the storage backend becomes temporarily slow.
        /// Any exception thrown by the persister is caught and logged to
        /// <see cref="Console.Error"/> rather than propagated, because unhandled
        /// exceptions in timer callbacks terminate the process.
        /// </summary>
        private async Task BackgroundSaveAsync()
        {
            if (_disposed) return;

            // Non-blocking acquire: skip this tick if a flush is already running.
            if (!await _saveLock.WaitAsync(0)) return;
            try
            {
                var state = _stateFactory();
                await _persister.SaveAsync(state);
                SaveCount++;
                LastSavedAt = state.SavedAt;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Persistence] Background save failed: {ex.Message}");
            }
            finally
            {
                _saveLock.Release();
            }
        }

        /// <summary>
        /// Stops the background timer and performs a final synchronous flush to
        /// capture any state changes that occurred since the last periodic save.
        /// <para>
        /// Because this is called automatically by <c>await using</c> disposal of
        /// <see cref="AdaptiveRetryPolicy"/>, a graceful application
        /// shutdown requires no explicit cleanup code beyond properly disposing the policy.
        /// </para>
        /// </summary>
        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;

            // Stop the background timer so no new ticks fire after this point.
            _timer?.Dispose();

            // Perform a final flush to capture the most recent state.
            try { await FlushAsync(); }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Persistence] Final flush failed: {ex.Message}");
            }

            _saveLock.Dispose();
        }
    }
}
