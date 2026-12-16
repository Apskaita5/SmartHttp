using A5Soft.DAL.Core.MicroOrm;
using A5Soft.Http.Logging.Dal.Records;

namespace A5Soft.Http.Logging.Dal.Maps
{
    /// <summary>
    /// The ORM map of <see cref="HttpAttemptRecord"/> (table http_attempts).
    /// </summary>
    /// <remarks>Insert only: rows are never updated by the logger. Nullable text columns keep null
    /// (defaultValue: null) instead of the field map's default empty string.</remarks>
    internal class HttpAttemptRecordMap : HttpAttemptRecord
    {
#pragma warning disable IDE0052 // Remove unread private members
        private static readonly IdentityMapParentInt64Autoincrement<HttpAttemptRecord> _identityMap =
            new IdentityMapParentInt64Autoincrement<HttpAttemptRecord>("http_attempts", "id", nameof(HttpAttemptRecord.Id),
                () => new HttpAttemptRecordMap(), c => c.Id, (c, v) => c.Id = v);

        private static readonly FieldMapGuid<HttpAttemptRecord> _operationIdMap =
            new FieldMapGuid<HttpAttemptRecord>("operation_id", nameof(HttpAttemptRecord.OperationId),
                (c, v) => c.OperationId = v, c => c.OperationId, FieldPersistenceType.CRUD);

        private static readonly FieldMapInt32<HttpAttemptRecord> _attemptMap =
            new FieldMapInt32<HttpAttemptRecord>("attempt", nameof(HttpAttemptRecord.Attempt),
                (c, v) => c.Attempt = v, c => c.Attempt, FieldPersistenceType.CRUD);

        private static readonly FieldMapString<HttpAttemptRecord> _legMap =
            new FieldMapString<HttpAttemptRecord>("leg", nameof(HttpAttemptRecord.Leg),
                (c, v) => c.Leg = v, c => c.Leg, FieldPersistenceType.CRUD);

        private static readonly FieldMapString<HttpAttemptRecord> _methodMap =
            new FieldMapString<HttpAttemptRecord>("method", nameof(HttpAttemptRecord.Method),
                (c, v) => c.Method = v, c => c.Method, FieldPersistenceType.CRUD);

        private static readonly FieldMapString<HttpAttemptRecord> _priorityMap =
            new FieldMapString<HttpAttemptRecord>("priority", nameof(HttpAttemptRecord.Priority),
                (c, v) => c.Priority = v, c => c.Priority, FieldPersistenceType.CRUD);

        private static readonly FieldMapString<HttpAttemptRecord> _hostMap =
            new FieldMapString<HttpAttemptRecord>("host", nameof(HttpAttemptRecord.Host),
                (c, v) => c.Host = v, c => c.Host, FieldPersistenceType.CRUD);

        private static readonly FieldMapString<HttpAttemptRecord> _endpointMap =
            new FieldMapString<HttpAttemptRecord>("endpoint", nameof(HttpAttemptRecord.Endpoint),
                (c, v) => c.Endpoint = v, c => c.Endpoint, FieldPersistenceType.CRUD);

        private static readonly FieldMapString<HttpAttemptRecord> _pathMap =
            new FieldMapString<HttpAttemptRecord>("path", nameof(HttpAttemptRecord.Path),
                (c, v) => c.Path = v, c => c.Path, FieldPersistenceType.CRUD);

        private static readonly FieldMapDateTime<HttpAttemptRecord> _startedUtcMap =
            new FieldMapDateTime<HttpAttemptRecord>("started_utc", nameof(HttpAttemptRecord.StartedUtc),
                (c, v) => c.StartedUtc = v, c => c.StartedUtc, FieldPersistenceType.CRUD);

        private static readonly FieldMapNullableDateTime<HttpAttemptRecord> _sentUtcMap =
            new FieldMapNullableDateTime<HttpAttemptRecord>("sent_utc", nameof(HttpAttemptRecord.SentUtc),
                (c, v) => c.SentUtc = v, c => c.SentUtc, FieldPersistenceType.CRUD);

        private static readonly FieldMapNullableDouble<HttpAttemptRecord> _timeToHeadersMsMap =
            new FieldMapNullableDouble<HttpAttemptRecord>("time_to_headers_ms", nameof(HttpAttemptRecord.TimeToHeadersMs),
                (c, v) => c.TimeToHeadersMs = v, c => c.TimeToHeadersMs, FieldPersistenceType.CRUD);

        private static readonly FieldMapNullableDouble<HttpAttemptRecord> _durationMsMap =
            new FieldMapNullableDouble<HttpAttemptRecord>("duration_ms", nameof(HttpAttemptRecord.DurationMs),
                (c, v) => c.DurationMs = v, c => c.DurationMs, FieldPersistenceType.CRUD);

        private static readonly FieldMapString<HttpAttemptRecord> _throttleKeyMap =
            new FieldMapString<HttpAttemptRecord>("throttle_key", nameof(HttpAttemptRecord.ThrottleKey),
                (c, v) => c.ThrottleKey = v, c => c.ThrottleKey, FieldPersistenceType.CRUD, defaultValue: null);

        private static readonly FieldMapString<HttpAttemptRecord> _throttleRuleMap =
            new FieldMapString<HttpAttemptRecord>("throttle_rule", nameof(HttpAttemptRecord.ThrottleRule),
                (c, v) => c.ThrottleRule = v, c => c.ThrottleRule, FieldPersistenceType.CRUD, defaultValue: null);

        private static readonly FieldMapDouble<HttpAttemptRecord> _throttleWaitMsMap =
            new FieldMapDouble<HttpAttemptRecord>("throttle_wait_ms", nameof(HttpAttemptRecord.ThrottleWaitMs),
                (c, v) => c.ThrottleWaitMs = v, c => c.ThrottleWaitMs, FieldPersistenceType.CRUD);

        private static readonly FieldMapNullableInt32<HttpAttemptRecord> _throttleInFlightMap =
            new FieldMapNullableInt32<HttpAttemptRecord>("throttle_in_flight", nameof(HttpAttemptRecord.ThrottleInFlight),
                (c, v) => c.ThrottleInFlight = v, c => c.ThrottleInFlight, FieldPersistenceType.CRUD);

        private static readonly FieldMapNullableInt32<HttpAttemptRecord> _throttleQueueLengthMap =
            new FieldMapNullableInt32<HttpAttemptRecord>("throttle_queue_length", nameof(HttpAttemptRecord.ThrottleQueueLength),
                (c, v) => c.ThrottleQueueLength = v, c => c.ThrottleQueueLength, FieldPersistenceType.CRUD);

        private static readonly FieldMapNullableDouble<HttpAttemptRecord> _throttleRateMap =
            new FieldMapNullableDouble<HttpAttemptRecord>("throttle_rate", nameof(HttpAttemptRecord.ThrottleRate),
                (c, v) => c.ThrottleRate = v, c => c.ThrottleRate, FieldPersistenceType.CRUD);

        private static readonly FieldMapNullableDateTime<HttpAttemptRecord> _throttlePausedUntilUtcMap =
            new FieldMapNullableDateTime<HttpAttemptRecord>("throttle_paused_until_utc", nameof(HttpAttemptRecord.ThrottlePausedUntilUtc),
                (c, v) => c.ThrottlePausedUntilUtc = v, c => c.ThrottlePausedUntilUtc, FieldPersistenceType.CRUD);

        private static readonly FieldMapString<HttpAttemptRecord> _throttleRejectReasonMap =
            new FieldMapString<HttpAttemptRecord>("throttle_reject_reason", nameof(HttpAttemptRecord.ThrottleRejectReason),
                (c, v) => c.ThrottleRejectReason = v, c => c.ThrottleRejectReason, FieldPersistenceType.CRUD, defaultValue: null);

        private static readonly FieldMapNullableDouble<HttpAttemptRecord> _throttleLowerBoundMsMap =
            new FieldMapNullableDouble<HttpAttemptRecord>("throttle_lower_bound_ms", nameof(HttpAttemptRecord.ThrottleLowerBoundMs),
                (c, v) => c.ThrottleLowerBoundMs = v, c => c.ThrottleLowerBoundMs, FieldPersistenceType.CRUD);

        private static readonly FieldMapNullableDouble<HttpAttemptRecord> _throttleExpectedMsMap =
            new FieldMapNullableDouble<HttpAttemptRecord>("throttle_expected_ms", nameof(HttpAttemptRecord.ThrottleExpectedMs),
                (c, v) => c.ThrottleExpectedMs = v, c => c.ThrottleExpectedMs, FieldPersistenceType.CRUD);

        private static readonly FieldMapNullableInt32<HttpAttemptRecord> _statusMap =
            new FieldMapNullableInt32<HttpAttemptRecord>("status", nameof(HttpAttemptRecord.Status),
                (c, v) => c.Status = v, c => c.Status, FieldPersistenceType.CRUD);

        private static readonly FieldMapNullableInt32<HttpAttemptRecord> _translatedStatusMap =
            new FieldMapNullableInt32<HttpAttemptRecord>("translated_status", nameof(HttpAttemptRecord.TranslatedStatus),
                (c, v) => c.TranslatedStatus = v, c => c.TranslatedStatus, FieldPersistenceType.CRUD);

        private static readonly FieldMapString<HttpAttemptRecord> _httpVersionMap =
            new FieldMapString<HttpAttemptRecord>("http_version", nameof(HttpAttemptRecord.HttpVersion),
                (c, v) => c.HttpVersion = v, c => c.HttpVersion, FieldPersistenceType.CRUD, defaultValue: null);

        private static readonly FieldMapString<HttpAttemptRecord> _contentTypeMap =
            new FieldMapString<HttpAttemptRecord>("content_type", nameof(HttpAttemptRecord.ContentType),
                (c, v) => c.ContentType = v, c => c.ContentType, FieldPersistenceType.CRUD, defaultValue: null);

        private static readonly FieldMapNullableInt64<HttpAttemptRecord> _contentLengthMap =
            new FieldMapNullableInt64<HttpAttemptRecord>("content_length", nameof(HttpAttemptRecord.ContentLength),
                (c, v) => c.ContentLength = v, c => c.ContentLength, FieldPersistenceType.CRUD);

        private static readonly FieldMapNullableDouble<HttpAttemptRecord> _retryAfterMsMap =
            new FieldMapNullableDouble<HttpAttemptRecord>("retry_after_ms", nameof(HttpAttemptRecord.RetryAfterMs),
                (c, v) => c.RetryAfterMs = v, c => c.RetryAfterMs, FieldPersistenceType.CRUD);

        private static readonly FieldMapNullableInt64<HttpAttemptRecord> _rateLimitLimitMap =
            new FieldMapNullableInt64<HttpAttemptRecord>("ratelimit_limit", nameof(HttpAttemptRecord.RateLimitLimit),
                (c, v) => c.RateLimitLimit = v, c => c.RateLimitLimit, FieldPersistenceType.CRUD);

        private static readonly FieldMapNullableInt64<HttpAttemptRecord> _rateLimitRemainingMap =
            new FieldMapNullableInt64<HttpAttemptRecord>("ratelimit_remaining", nameof(HttpAttemptRecord.RateLimitRemaining),
                (c, v) => c.RateLimitRemaining = v, c => c.RateLimitRemaining, FieldPersistenceType.CRUD);

        private static readonly FieldMapNullableDateTime<HttpAttemptRecord> _rateLimitResetUtcMap =
            new FieldMapNullableDateTime<HttpAttemptRecord>("ratelimit_reset_utc", nameof(HttpAttemptRecord.RateLimitResetUtc),
                (c, v) => c.RateLimitResetUtc = v, c => c.RateLimitResetUtc, FieldPersistenceType.CRUD);

        private static readonly FieldMapString<HttpAttemptRecord> _rateLimitPolicyMap =
            new FieldMapString<HttpAttemptRecord>("ratelimit_policy", nameof(HttpAttemptRecord.RateLimitPolicy),
                (c, v) => c.RateLimitPolicy = v, c => c.RateLimitPolicy, FieldPersistenceType.CRUD, defaultValue: null);

        private static readonly FieldMapString<HttpAttemptRecord> _outcomeMap =
            new FieldMapString<HttpAttemptRecord>("outcome", nameof(HttpAttemptRecord.Outcome),
                (c, v) => c.Outcome = v, c => c.Outcome, FieldPersistenceType.CRUD);

        private static readonly FieldMapBool<HttpAttemptRecord> _isTransientMap =
            new FieldMapBool<HttpAttemptRecord>("is_transient", nameof(HttpAttemptRecord.IsTransient),
                (c, v) => c.IsTransient = v, c => c.IsTransient, FieldPersistenceType.CRUD);

        private static readonly FieldMapBool<HttpAttemptRecord> _blamesServerMap =
            new FieldMapBool<HttpAttemptRecord>("blames_server", nameof(HttpAttemptRecord.BlamesServer),
                (c, v) => c.BlamesServer = v, c => c.BlamesServer, FieldPersistenceType.CRUD);

        private static readonly FieldMapString<HttpAttemptRecord> _errorTypeMap =
            new FieldMapString<HttpAttemptRecord>("error_type", nameof(HttpAttemptRecord.ErrorType),
                (c, v) => c.ErrorType = v, c => c.ErrorType, FieldPersistenceType.CRUD, defaultValue: null);

        private static readonly FieldMapString<HttpAttemptRecord> _errorDetailMap =
            new FieldMapString<HttpAttemptRecord>("error_detail", nameof(HttpAttemptRecord.ErrorDetail),
                (c, v) => c.ErrorDetail = v, c => c.ErrorDetail, FieldPersistenceType.CRUD, defaultValue: null, trimValue: false);

        private static readonly FieldMapNullableDouble<HttpAttemptRecord> _nextDelayMsMap =
            new FieldMapNullableDouble<HttpAttemptRecord>("next_delay_ms", nameof(HttpAttemptRecord.NextDelayMs),
                (c, v) => c.NextDelayMs = v, c => c.NextDelayMs, FieldPersistenceType.CRUD);

        private static readonly FieldMapString<HttpAttemptRecord> _detailsJsonMap =
            new FieldMapString<HttpAttemptRecord>("details_json", nameof(HttpAttemptRecord.DetailsJson),
                (c, v) => c.DetailsJson = v, c => c.DetailsJson, FieldPersistenceType.CRUD, defaultValue: null, trimValue: false);
#pragma warning restore IDE0052
    }
}
