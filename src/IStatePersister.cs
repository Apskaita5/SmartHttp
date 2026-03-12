using A5Soft.SmartHttp.Persistence;
using System.Threading;
using System.Threading.Tasks;

namespace A5Soft.SmartHttp
{
    /// <summary>
    /// Abstraction over the physical storage backend used to persist and retrieve
    /// <see cref="RetryPolicyState"/> snapshots.
    /// <para>
    /// Implement this interface to add alternative backends such as Redis, a
    /// relational database, or cloud blob storage.
    /// </para>
    /// </summary>
    public interface IStatePersister
    {
        /// <summary>
        /// Persists the supplied <paramref name="state"/> snapshot to the backing store.
        /// Implementations must guarantee that a partially-written file or record is
        /// never visible to a concurrent <see cref="LoadAsync"/> call (i.e. writes
        /// must be effectively atomic from the reader's perspective).
        /// </summary>
        /// <param name="state">
        /// The full policy state snapshot to persist. The implementation is permitted
        /// to mutate <see cref="RetryPolicyState.SavedAt"/> before writing.
        /// </param>
        /// <param name="ct">
        /// Token used to cancel the save operation. Cancellation after the write has
        /// been committed to storage is safe; the committed data will be used on the
        /// next <see cref="LoadAsync"/> call.
        /// </param>
        Task SaveAsync(RetryPolicyState state, CancellationToken ct = default);

        /// <summary>
        /// Loads and deserialises the most recently persisted
        /// <see cref="RetryPolicyState"/> snapshot from the backing store.
        /// </summary>
        /// <param name="ct">Token used to cancel the load operation.</param>
        /// <returns>
        /// The restored snapshot, or <see langword="null"/> if no persisted state
        /// exists yet (first run) or if the stored data is corrupt and cannot be
        /// deserialised safely.
        /// </returns>
        Task<RetryPolicyState> LoadAsync(CancellationToken ct = default);
    }
}
