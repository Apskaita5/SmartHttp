using A5Soft.Http.Internal;
using System;

namespace A5Soft.Http.Diagnostics.Context
{
    /// <summary>
    /// The result of a single request. Further data (status codes, headers, throttling estimates)
    /// is on the <see cref="HttpAttemptContext"/>.
    /// </summary>
    public sealed class HttpOutcome
    {
        private static readonly HttpOutcome SuccessOutcome = new HttpOutcome(HttpOutcomeKind.Success, false, null,
            null, null);
        private static readonly HttpOutcome CancelledOutcome = new HttpOutcome(HttpOutcomeKind.Cancelled, false,
            null, null, null);


        private HttpOutcome(HttpOutcomeKind kind, bool isTransient, Exception exception, string detail,
            HttpAttemptContext cause)
        {
            Kind = kind;
            IsTransient = isTransient;
            Exception = exception;
            Detail = detail;
            Cause = cause;
        }


        /// <summary>
        /// What happened.
        /// </summary>
        public HttpOutcomeKind Kind { get; }

        /// <summary>
        /// Whether the request succeeded.
        /// </summary>
        public bool IsSuccess => Kind == HttpOutcomeKind.Success;

        /// <summary>
        /// Whether the failure might go away when the request is repeated.
        /// </summary>
        public bool IsTransient { get; }

        /// <summary>
        /// Whether the server is responsible for the failure (status code, timeout, network, TLS);
        /// decides whether the throttle advisor is asked.
        /// </summary>
        public bool BlamesServer => Kind == HttpOutcomeKind.StatusCode || Kind == HttpOutcomeKind.Timeout
            || Kind == HttpOutcomeKind.Network || Kind == HttpOutcomeKind.Tls;

        /// <summary>
        /// The exception behind the outcome (timeout, network, TLS, target); null otherwise.
        /// </summary>
        public Exception Exception { get; }

        /// <summary>
        /// A human readable reason: why the MIME type was rejected, why the throttle rejected
        /// the request, etc.; null if there is nothing to add.
        /// </summary>
        public string Detail { get; }

        /// <summary>
        /// For <see cref="HttpOutcomeKind.Interrupted"/>: the download attempt whose failure broke the upload.
        /// </summary>
        public HttpAttemptContext Cause { get; }


        /// <inheritdoc />
        public override string ToString()
        {
            return null == Detail ? Kind.ToString() : $"{Kind}: {Detail}";
        }


        internal static HttpOutcome Success() => SuccessOutcome;

        internal static HttpOutcome Cancelled() => CancelledOutcome;

        internal static HttpOutcome StatusFailure(bool isTransient)
        {
            return new HttpOutcome(HttpOutcomeKind.StatusCode, isTransient, null, null, null);
        }

        internal static HttpOutcome NetworkFailure(Exception exception, IHttpRequestOptions options)
        {
            HttpOutcomeKind kind;
            switch (HttpExceptionClassifier.GetFailureKind(exception))
            {
                case HttpFailureKind.Timeout:
                    kind = HttpOutcomeKind.Timeout;
                    break;
                case HttpFailureKind.Tls:
                    kind = HttpOutcomeKind.Tls;
                    break;
                default:
                    kind = HttpOutcomeKind.Network;
                    break;
            }

            var isTransient = options?.IsTransientException(exception) ?? HttpExceptionClassifier.IsTransient(exception);
            return new HttpOutcome(kind, isTransient, exception, exception?.Message, null);
        }

        internal static HttpOutcome Throttled(string reason)
        {
            return new HttpOutcome(HttpOutcomeKind.Throttled, true, null, reason, null);
        }

        internal static HttpOutcome ContentTypeRejected(string reason)
        {
            return new HttpOutcome(HttpOutcomeKind.ContentType, false, null, reason, null);
        }

        internal static HttpOutcome TargetFailure(Exception exception)
        {
            return new HttpOutcome(HttpOutcomeKind.Target, false, exception, exception?.Message, null);
        }

        internal static HttpOutcome Interrupted(HttpAttemptContext cause)
        {
            return new HttpOutcome(HttpOutcomeKind.Interrupted, false, cause?.Outcome?.Exception,
                "The download failed while it was being uploaded.", cause);
        }
    }
}
