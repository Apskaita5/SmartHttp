using A5Soft.Http.Diagnostics.Context;
using A5Soft.Http.Logging.Dal.Records;
using System;
using System.Collections.Generic;
using System.Linq;

namespace A5Soft.Http.Logging.Dal.Internal
{
    /// <summary>
    /// Turns the library's log contexts into table rows: picks the analysis columns, writes the
    /// details JSON and redacts secrets. Runs on the logger's background task.
    /// </summary>
    internal sealed class HttpLogRecordFactory
    {
        private const string Redacted = "***";

        private readonly DalHttpLoggerOptions _options;


        public HttpLogRecordFactory(DalHttpLoggerOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }


        /// <summary>
        /// The month (first moment, UTC) whose database an operation and all its attempts go to:
        /// the month the operation started, so that an operation is never split between two months.
        /// </summary>
        public static DateTime MonthOf(DateTimeOffset startedUtc)
        {
            var utc = startedUtc.UtcDateTime;
            return new DateTime(utc.Year, utc.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        }

        public HttpAttemptRecord CreateAttempt(HttpAttemptContext attempt)
        {
            if (null == attempt) throw new ArgumentNullException(nameof(attempt));

            var response = attempt.Response;
            var rateLimit = response?.RateLimit;
            var state = attempt.ThrottleState;
            var estimate = attempt.ThrottleEstimate;
            var outcome = attempt.Outcome;

            return new HttpAttemptRecord
            {
                OperationId = attempt.Operation.OperationId,
                Attempt = attempt.Attempt,
                Leg = attempt.Leg.ToString(),
                Method = Cut(attempt.Method, 10),
                Priority = attempt.Priority.ToString(),
                Host = Cut(attempt.Url.BaseUrl, 255),
                Endpoint = Cut(attempt.Url.PathTemplate, 500),
                Path = Cut(attempt.Url.Path, 1000),
                StartedUtc = ToStored(attempt.StartedUtc),
                SentUtc = ToStored(attempt.SentUtc),
                TimeToHeadersMs = attempt.TimeToHeaders?.TotalMilliseconds,
                DurationMs = attempt.Duration?.TotalMilliseconds,
                ThrottleKey = Cut(attempt.ThrottleKey, 800),
                ThrottleRule = Cut(attempt.ThrottleRuleId, 100),
                ThrottleWaitMs = attempt.ThrottleWait.TotalMilliseconds,
                ThrottleInFlight = state?.InFlight,
                ThrottleQueueLength = state?.QueueLength,
                ThrottleRate = state?.CurrentRatePerSecond,
                ThrottlePausedUntilUtc = ToStored(state?.PausedUntilUtc),
                ThrottleRejectReason = Cut(estimate?.Reason, 500),
                ThrottleLowerBoundMs = estimate?.LowerBound.TotalMilliseconds,
                ThrottleExpectedMs = estimate?.Expected?.TotalMilliseconds,
                Status = response?.StatusCode,
                TranslatedStatus = response?.TranslatedStatusCode,
                HttpVersion = Cut(response?.HttpVersion, 10),
                ContentType = Cut(response?.ContentType, 255),
                ContentLength = response?.ContentLength,
                RetryAfterMs = rateLimit?.RetryAfter?.TotalMilliseconds,
                RateLimitLimit = rateLimit?.Limit,
                RateLimitRemaining = rateLimit?.Remaining,
                RateLimitResetUtc = ToStored(rateLimit?.ResetUtc),
                RateLimitPolicy = Cut(rateLimit?.Policy, 255),
                Outcome = outcome?.Kind.ToString() ?? "Unknown",
                IsTransient = outcome?.IsTransient ?? false,
                BlamesServer = outcome?.BlamesServer ?? false,
                ErrorType = Cut(GetErrorType(outcome?.Exception), 255),
                ErrorDetail = Cut(outcome?.Detail ?? outcome?.Exception?.Message, 2000),
                NextDelayMs = attempt.NextDelay?.TotalMilliseconds,
                DetailsJson = null == attempt.Details ? null : GetDetailsJson(attempt)
            };
        }

        public HttpOperationRecord CreateOperation(HttpOperationContext operation)
        {
            if (null == operation) throw new ArgumentNullException(nameof(operation));

            var last = operation.LastAttempt;

            return new HttpOperationRecord
            {
                OperationId = operation.OperationId,
                Kind = operation.Kind.ToString(),
                StartedUtc = ToStored(operation.StartedUtc),
                DurationMs = operation.Duration?.TotalMilliseconds,
                Succeeded = operation.Succeeded,
                Attempts = operation.Attempts.Count,
                RetryDelayMs = operation.TotalRetryDelay.TotalMilliseconds,
                ThrottleWaitMs = operation.TotalThrottleWait.TotalMilliseconds,
                Host = Cut(last?.Url.BaseUrl, 255) ?? string.Empty,
                Endpoint = Cut(last?.Url.PathTemplate, 500) ?? string.Empty,
                FinalOutcome = last?.Outcome?.Kind.ToString() ?? "None",
                FinalStatus = last?.Response?.StatusCode
            };
        }


        #region Details JSON

        private string GetDetailsJson(HttpAttemptContext attempt)
        {
            var details = attempt.Details;
            var json = new JsonText().BeginObject();

            if (attempt.Url.Query?.Count > 0)
            {
                json.Name("query").BeginObject();
                foreach (var group in attempt.Url.Query.GroupBy(q => q.Key ?? string.Empty))
                {
                    json.Property(group.Key, _options.RedactedQueryParameters.Contains(group.Key)
                        ? Redacted : string.Join(", ", group.Select(q => q.Value)));
                }
                json.EndObject();
            }

            WriteHeaders(json, "requestHeaders", details.RequestHeaders);
            WriteCookies(json, "requestCookies", details.RequestCookies);
            WriteBody(json, "requestBody", details.RequestBody);

            WriteHeaders(json, "responseHeaders", attempt.Response?.Headers);
            WriteCookies(json, "responseCookies", attempt.Response?.Cookies);
            if (attempt.Response?.DeletedCookies?.Count > 0)
            {
                json.Name("deletedCookies").BeginArray();
                foreach (var name in attempt.Response.DeletedCookies) json.Value(name);
                json.EndArray();
            }
            WriteBody(json, "responseBody", details.ResponseBody);

            var exception = attempt.Outcome?.Exception;
            if (null != exception) json.Property("exception", Cut(exception.ToString(), _options.MaxExceptionChars));

            return json.EndObject().ToString();
        }

        private void WriteHeaders(JsonText json, string name, IReadOnlyDictionary<string, IReadOnlyList<string>> headers)
        {
            if (null == headers || headers.Count < 1) return;

            json.Name(name).BeginObject();
            foreach (var header in headers)
            {
                json.Property(header.Key, _options.RedactedHeaders.Contains(header.Key)
                    ? Redacted : string.Join(", ", header.Value ?? Array.Empty<string>()));
            }
            json.EndObject();
        }

        private void WriteCookies(JsonText json, string name, IReadOnlyDictionary<string, string> cookies)
        {
            if (null == cookies || cookies.Count < 1) return;

            json.Name(name).BeginObject();
            foreach (var cookie in cookies)
            {
                json.Property(cookie.Key, _options.RedactCookieValues ? Redacted : cookie.Value);
            }
            json.EndObject();
        }

        private void WriteBody(JsonText json, string name, HttpBodyInfo body)
        {
            if (null == body || body.Kind == HttpBodyKind.None) return;

            json.Name(name).BeginObject()
                .Property("kind", body.Kind.ToString())
                .Property("contentType", body.ContentType)
                .Property("length", body.Length);

            if (body.Kind == HttpBodyKind.Form) json.Property("text", RedactForm(body.Text));
            else if (null != body.Text) json.Property("text", body.Text);
            if (body.IsTruncated) json.Property("truncated", true);

            if (body.Parts?.Count > 0)
            {
                json.Name("parts").BeginArray();
                foreach (var part in body.Parts)
                {
                    json.BeginObject()
                        .Property("name", part.Name)
                        .Property("fileName", part.FileName)
                        .Property("contentType", part.ContentType)
                        .Property("length", part.Length);
                    if (null != part.Text)
                    {
                        json.Property("text", null != part.Name && _options.RedactedFormFields.Contains(part.Name)
                            ? Redacted : part.Text);
                    }
                    if (part.IsTruncated) json.Property("truncated", true);
                    json.EndObject();
                }
                json.EndArray();
            }

            json.EndObject();
        }

        /// <summary>
        /// Replaces the values of the redacted fields in an url encoded form body.
        /// </summary>
        private string RedactForm(string form)
        {
            if (string.IsNullOrEmpty(form) || _options.RedactedFormFields.Count < 1) return form;

            return string.Join("&", form.Split('&').Select(pair =>
            {
                var separator = pair.IndexOf('=');
                var rawName = separator < 0 ? pair : pair.Substring(0, separator);
                return _options.RedactedFormFields.Contains(DecodeFormName(rawName)) ? rawName + "=" + Redacted : pair;
            }));
        }

        private static string DecodeFormName(string rawName)
        {
            try
            {
                return Uri.UnescapeDataString(rawName.Replace('+', ' '));
            }
            catch (Exception)
            {
                return rawName;
            }
        }

        #endregion

        #region Helpers

        /// <summary>
        /// UTC as a DateTime of unspecified kind: drivers then store it without a time zone marker,
        /// so that all stored times have the same text form (and sort correctly in SQLite).
        /// </summary>
        private static DateTime ToStored(DateTimeOffset value)
        {
            return DateTime.SpecifyKind(value.UtcDateTime, DateTimeKind.Unspecified);
        }

        private static DateTime? ToStored(DateTimeOffset? value)
        {
            return value.HasValue ? ToStored(value.Value) : (DateTime?)null;
        }

        /// <summary>
        /// The exception type names, outermost first, at most three levels: e.g.
        /// HttpRequestException/SocketException.
        /// </summary>
        private static string GetErrorType(Exception exception)
        {
            if (null == exception) return null;

            var names = new List<string>(3);
            for (var current = exception; null != current && names.Count < 3; current = current.InnerException)
            {
                names.Add(current.GetType().Name);
            }
            return string.Join("/", names);
        }

        private static string Cut(string value, int maxLength)
        {
            return null == value || value.Length <= maxLength ? value : value.Substring(0, maxLength);
        }

        #endregion
    }
}
