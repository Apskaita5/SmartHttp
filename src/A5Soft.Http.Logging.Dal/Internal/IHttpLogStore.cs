using A5Soft.Http.Logging.Dal.Records;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace A5Soft.Http.Logging.Dal.Internal
{
    /// <summary>
    /// Where the logger's background task writes batches: the DAL in production, a fake in tests.
    /// Called from one task only, never concurrently.
    /// </summary>
    internal interface IHttpLogStore : IDisposable
    {
        /// <summary>
        /// Writes the records of one month in one transaction; throws if that fails.
        /// </summary>
        Task WriteAsync(DateTime month, IReadOnlyList<HttpAttemptRecord> attempts,
            IReadOnlyList<HttpOperationRecord> operations);

        /// <summary>
        /// Forgets the open database of the month (after a failure), so that the next write opens
        /// (and if needed re-creates) it again.
        /// </summary>
        void Reset(DateTime month);
    }
}
