using A5Soft.Http.Diagnostics;
using A5Soft.Http.Diagnostics.Context;
using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace A5Soft.Http.Internal
{
    /// <summary>
    /// Internal extension (helper) methods for http operations.
    /// </summary>
    internal static class HttpExtensions
    {
        private static readonly object RandomLock = new object();
        private static readonly Random Random = new Random();


        internal static Uri GetEffectiveUri(this HttpRequestMessage request, Uri baseAddress)
        {
            var uri = request.RequestUri;
            if (null == uri) return baseAddress;
            if (uri.IsAbsoluteUri) return uri;
            return null == baseAddress ? null : new Uri(baseAddress, uri);
        }

        internal static bool IsIdempotent(this HttpMethod method)
        {
            return method == HttpMethod.Get
                || method == HttpMethod.Head
                || method == HttpMethod.Options
                || method == HttpMethod.Trace
                || method == HttpMethod.Put
                || method == HttpMethod.Delete;
        }

        internal static IHttpRetryPolicy GetRetryPolicy(this IHttpRequestOptions options)
        {
            return options.RetryPolicy ?? DefaultHttpRetryPolicy.Instance;
        }

        internal static bool IsSampled(this IHttpLogger logger)
        {
            if (null == logger) return false;

            var rate = logger.Policy?.SuccessDetailSampleRate ?? 0;
            if (rate <= 0) return false;
            if (rate >= 1) return true;

            lock (RandomLock) return Random.NextDouble() < rate;
        }

        internal static HttpStatusCode TranslateStatus(this IHttpRequestOptions options, HttpStatusCode received)
        {
            return options.TryTranslateHttpStatusCode(received, out var translated) ? translated : received;
        }

        /// <summary>
        /// Gets the file name: the explicit one, then Content-Disposition, then the last URI segment,
        /// then null; directory components removed.
        /// </summary>
        internal static string ResolveDownloadedFileName(this ContentDispositionHeaderValue disposition,
            string explicitName, string downloadUrl)
        {
            var candidates = new[]
            {
                explicitName,
                disposition?.FileNameStar,
                disposition?.FileName,
                GetLastUriSegment(downloadUrl)
            };

            foreach (var candidate in candidates)
            {
                var name = StripDirectories(candidate);
                if (!string.IsNullOrWhiteSpace(name)) return name;
            }

            return null;
        }

        /// <summary>
        /// Captures the request and response details for a failed or sampled successful request,
        /// while the request still exists. Never throws.
        /// </summary>
        internal static async Task CaptureDetailsIfNeededAsync(this HttpAttemptContext attempt, HttpRequestMessage request,
            bool sampled)
        {
            var logger = attempt.Options.Logger;
            if (null == logger || null == attempt.Outcome || (attempt.Outcome.IsSuccess && !sampled)) return;

            try
            {
                attempt.Details = await HttpDetailsCapture.CaptureAsync(request, attempt,
                    logger.Policy?.MaxBodyChars ?? HttpLogPolicy.DefaultMaxBodyChars)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Trace.TraceError($"A5Soft.Http failed to capture request details: {ex}");
            }
        }

        /// <summary>
        /// Logs every completed attempt of the operation that has not been logged yet.
        /// </summary>
        internal static void LogPendingAttempts(this HttpOperationContext operation)
        {
            var attempts = operation.Attempts;          // indexed: no enumerator, no closure
            for (var i = 0; i < attempts.Count; i++)
            {
                var attempt = attempts[i];
                var logger = attempt.Options.Logger;
                if (null == logger || null == attempt.Outcome || attempt.IsLogged) continue;

                attempt.IsLogged = true;
                try
                {
                    logger.LogAttempt(attempt);
                }
                catch (Exception ex)
                {
                    Trace.TraceError($"A5Soft.Http logger failed: {ex}");
                }
            }
        }

        /// <summary>
        /// Logs the pending attempts and the operation, once.
        /// </summary>
        internal static void FinishOperation(this HttpOperationContext operation, IHttpLogger logger, bool succeeded)
        {
            if (operation.IsFinished) return;

            operation.LogPendingAttempts();
            operation.Finish(succeeded);

            if (null == logger) return;
            try
            {
                logger.LogOperation(operation);
            }
            catch (Exception ex)
            {
                Trace.TraceError($"A5Soft.Http logger failed: {ex}");
            }
        }


        private static string StripDirectories(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;

            // Path.GetFileName on Linux does not treat '\' as a separator
            var name = value.Trim().Trim('"').Trim();
            var lastSeparator = Math.Max(name.LastIndexOf('/'), name.LastIndexOf('\\'));
            if (lastSeparator >= 0) name = name.Substring(lastSeparator + 1).Trim();

            return name == "." || name == ".." ? null : name;
        }

        private static string GetLastUriSegment(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;

            var path = uri.AbsolutePath;
            var segment = path.Substring(path.LastIndexOf('/') + 1);
            try
            {
                return Uri.UnescapeDataString(segment);
            }
            catch (Exception)
            {
                return segment;
            }
        }
    }
}
