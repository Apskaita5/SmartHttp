using A5Soft.DAL.Core.MicroOrm;
using A5Soft.Http.Logging.Dal.Records;

namespace A5Soft.Http.Logging.Dal.Maps
{
    /// <summary>
    /// The ORM map of <see cref="HttpOperationRecord"/> (table http_operations).
    /// </summary>
    /// <remarks>Insert only: rows are never updated by the logger. Nullable text columns keep null
    /// (defaultValue: null) instead of the field map's default empty string.</remarks>
    internal class HttpOperationRecordMap : HttpOperationRecord
    {
#pragma warning disable IDE0052 // Remove unread private members
        private static readonly IdentityMapParentInt64Autoincrement<HttpOperationRecord> _identityMap =
            new IdentityMapParentInt64Autoincrement<HttpOperationRecord>("http_operations", "id", nameof(HttpOperationRecord.Id),
                () => new HttpOperationRecordMap(), c => c.Id, (c, v) => c.Id = v);

        private static readonly FieldMapGuid<HttpOperationRecord> _operationIdMap =
            new FieldMapGuid<HttpOperationRecord>("operation_id", nameof(HttpOperationRecord.OperationId),
                (c, v) => c.OperationId = v, c => c.OperationId, FieldPersistenceType.CRUD);

        private static readonly FieldMapString<HttpOperationRecord> _kindMap =
            new FieldMapString<HttpOperationRecord>("kind", nameof(HttpOperationRecord.Kind),
                (c, v) => c.Kind = v, c => c.Kind, FieldPersistenceType.CRUD);

        private static readonly FieldMapDateTime<HttpOperationRecord> _startedUtcMap =
            new FieldMapDateTime<HttpOperationRecord>("started_utc", nameof(HttpOperationRecord.StartedUtc),
                (c, v) => c.StartedUtc = v, c => c.StartedUtc, FieldPersistenceType.CRUD);

        private static readonly FieldMapNullableDouble<HttpOperationRecord> _durationMsMap =
            new FieldMapNullableDouble<HttpOperationRecord>("duration_ms", nameof(HttpOperationRecord.DurationMs),
                (c, v) => c.DurationMs = v, c => c.DurationMs, FieldPersistenceType.CRUD);

        private static readonly FieldMapNullableBool<HttpOperationRecord> _succeededMap =
            new FieldMapNullableBool<HttpOperationRecord>("succeeded", nameof(HttpOperationRecord.Succeeded),
                (c, v) => c.Succeeded = v, c => c.Succeeded, FieldPersistenceType.CRUD);

        private static readonly FieldMapInt32<HttpOperationRecord> _attemptsMap =
            new FieldMapInt32<HttpOperationRecord>("attempts", nameof(HttpOperationRecord.Attempts),
                (c, v) => c.Attempts = v, c => c.Attempts, FieldPersistenceType.CRUD);

        private static readonly FieldMapDouble<HttpOperationRecord> _retryDelayMsMap =
            new FieldMapDouble<HttpOperationRecord>("retry_delay_ms", nameof(HttpOperationRecord.RetryDelayMs),
                (c, v) => c.RetryDelayMs = v, c => c.RetryDelayMs, FieldPersistenceType.CRUD);

        private static readonly FieldMapDouble<HttpOperationRecord> _throttleWaitMsMap =
            new FieldMapDouble<HttpOperationRecord>("throttle_wait_ms", nameof(HttpOperationRecord.ThrottleWaitMs),
                (c, v) => c.ThrottleWaitMs = v, c => c.ThrottleWaitMs, FieldPersistenceType.CRUD);

        private static readonly FieldMapString<HttpOperationRecord> _hostMap =
            new FieldMapString<HttpOperationRecord>("host", nameof(HttpOperationRecord.Host),
                (c, v) => c.Host = v, c => c.Host, FieldPersistenceType.CRUD);

        private static readonly FieldMapString<HttpOperationRecord> _endpointMap =
            new FieldMapString<HttpOperationRecord>("endpoint", nameof(HttpOperationRecord.Endpoint),
                (c, v) => c.Endpoint = v, c => c.Endpoint, FieldPersistenceType.CRUD);

        private static readonly FieldMapString<HttpOperationRecord> _finalOutcomeMap =
            new FieldMapString<HttpOperationRecord>("final_outcome", nameof(HttpOperationRecord.FinalOutcome),
                (c, v) => c.FinalOutcome = v, c => c.FinalOutcome, FieldPersistenceType.CRUD);

        private static readonly FieldMapNullableInt32<HttpOperationRecord> _finalStatusMap =
            new FieldMapNullableInt32<HttpOperationRecord>("final_status", nameof(HttpOperationRecord.FinalStatus),
                (c, v) => c.FinalStatus = v, c => c.FinalStatus, FieldPersistenceType.CRUD);
#pragma warning restore IDE0052
    }
}
