using A5Soft.Http.Diagnostics.Context;
using System;
using System.Net.Http;
using System.Text;

namespace A5Soft.Http
{
    /// <summary>
    /// Extended exception thrown when an http call fails.
    /// </summary>
    public class HttpException : HttpRequestException
    {
        /// <summary>
        /// URL that the request to failed.
        /// </summary>
        public string Url { get; }

        /// <summary>
        /// Why the request failed.
        /// </summary>
        public HttpFailureKind FailureKind { get; }

        /// <summary>
        /// Http status code returned (if any).
        /// </summary>
        public int? Status { get; }

        /// <summary>
        /// Translated Http status code (if any).
        /// </summary>
        public int? TranslatedStatus { get; }

        /// <summary>
        /// Http response string (if any), not truncated.
        /// </summary>
        public string Response { get; }

        /// <summary>
        /// Whether the failure is classified as transient.
        /// </summary>
        public bool IsTransient { get; }

        /// <summary>
        /// How many retry attempts were taken.
        /// </summary>
        public int RetryAttempts { get; }

        /// <summary>
        /// The earliest time, counted from when this exception was created, after which a new call to the
        /// same server makes sense. Null if the failure is not transient or nothing suggests a wait.
        /// Taken from: the Retry-After of a 429 or 503 (after translation), an exhausted rate-limit budget
        /// (until its reset), the remaining pause on the server's throttle key, or the throttle's estimate
        /// for a request it rejected.
        /// </summary>
        public TimeSpan? RetryNoSoonerThan { get; }


        /// <summary>
        /// Creates a new Http exception.
        /// </summary>
        /// <param name="url">an url that failed</param>
        /// <param name="failureKind">why the request failed</param>
        /// <param name="actualStatus">Http status code returned (if any)</param>
        /// <param name="translatedStatus">translated Http status code (if any)</param>
        /// <param name="response">Http response string (if any)</param>
        /// <param name="isTransient">whether the failure is classified as transient</param>
        /// <param name="retryAttempts">how many retry attempts were taken</param>
        /// <param name="innerException">actual exception (if any)</param>
        /// <param name="maxResponseLengthInMessage">the maximum number of response characters
        /// to include in the exception message</param>
        /// <param name="retryNoSoonerThan">the earliest time after which a new call makes sense (if known)</param>
        /// <param name="detail">a human readable reason to include in the message (if any)</param>
        public HttpException(string url, HttpFailureKind failureKind, int? actualStatus, int? translatedStatus,
            string response, bool isTransient, int retryAttempts, Exception innerException,
            int maxResponseLengthInMessage = 2048, TimeSpan? retryNoSoonerThan = null, string detail = null)
            : base(GetMessageFor(url, failureKind, actualStatus, translatedStatus, response, isTransient,
                retryAttempts, innerException, maxResponseLengthInMessage, retryNoSoonerThan, detail), innerException)
        {
            Url = url;
            FailureKind = failureKind;
            Status = actualStatus;
            TranslatedStatus = translatedStatus;
            Response = response;
            IsTransient = isTransient;
            RetryAttempts = retryAttempts;
            RetryNoSoonerThan = retryNoSoonerThan;
        }

        /// <summary>
        /// Creates the exception for the failed request specified.
        /// </summary>
        internal HttpException(HttpAttemptContext attempt, TimeSpan? retryNoSoonerThan)
            : this(attempt.Url.Url, ToFailureKind(attempt.Outcome.Kind), attempt.Response?.StatusCode,
                attempt.Response?.TranslatedStatusCode, attempt.ErrorResponse, attempt.Outcome.IsTransient,
                attempt.Attempt, attempt.Outcome.Exception, attempt.Options.MaxErrorResponseLength,
                retryNoSoonerThan, attempt.Outcome.Exception == null ? attempt.Outcome.Detail : null)
        { }


        private static HttpFailureKind ToFailureKind(HttpOutcomeKind kind)
        {
            switch (kind)
            {
                case HttpOutcomeKind.Timeout:
                    return HttpFailureKind.Timeout;
                case HttpOutcomeKind.Tls:
                    return HttpFailureKind.Tls;
                case HttpOutcomeKind.Network:
                case HttpOutcomeKind.Interrupted:
                    return HttpFailureKind.Network;
                case HttpOutcomeKind.Throttled:
                    return HttpFailureKind.Throttled;
                case HttpOutcomeKind.ContentType:
                    return HttpFailureKind.ContentType;
                case HttpOutcomeKind.Target:
                    return HttpFailureKind.Target;
                default:
                    return HttpFailureKind.StatusCode;
            }
        }

        private static string GetMessageFor(string url, HttpFailureKind failureKind, int? actualStatus,
            int? translatedStatus, string response, bool isTransient, int retryAttempts, Exception ex,
            int maxResponseLength, TimeSpan? retryNoSoonerThan, string detail)
        {
            var builder = new StringBuilder();

            switch (failureKind)
            {
                case HttpFailureKind.StatusCode:
                    builder.AppendLine($"Http response code {actualStatus} does not indicate success. Url: {url}");
                    break;
                case HttpFailureKind.Timeout:
                    builder.AppendLine($"The request timed out. Url: {url}");
                    break;
                case HttpFailureKind.Network:
                    builder.AppendLine($"A network error prevented the request from completing. Url: {url}");
                    break;
                case HttpFailureKind.Tls:
                    builder.AppendLine($"A TLS or server certificate error prevented the request. Url: {url}");
                    break;
                case HttpFailureKind.Target:
                    builder.AppendLine($"Failed to write the downloaded content to the target. Url: {url}");
                    break;
                case HttpFailureKind.ContentType:
                    builder.AppendLine($"The response content type is not allowed. Url: {url}");
                    break;
                case HttpFailureKind.Throttled:
                    builder.AppendLine($"The request was not sent: it could not be admitted by the throttle in time. Url: {url}");
                    break;
                default:
                    builder.AppendLine($"The request failed. Url: {url}");
                    break;
            }

            if (failureKind != HttpFailureKind.StatusCode && actualStatus.HasValue)
                builder.AppendLine($"Http response code received: {actualStatus}.");

            if (actualStatus.HasValue && translatedStatus.HasValue && translatedStatus.Value != actualStatus.Value)
                builder.AppendLine($"Http response code {actualStatus} has been translated by the request options as {translatedStatus}.");

            if (!string.IsNullOrWhiteSpace(detail)) builder.AppendLine($"Detail: {detail}");

            if (null != ex) builder.AppendLine($"Inner exception: {ex.Message}");

            if (!string.IsNullOrWhiteSpace(response))
            {
                if (maxResponseLength <= 0)
                    builder.AppendLine($"Response content omitted ({response.Length} characters).");
                else if (response.Length > maxResponseLength)
                    builder.AppendLine($"Response content (first {maxResponseLength} of {response.Length} characters): {response.Substring(0, maxResponseLength)}");
                else builder.AppendLine($"Response content: {response}");
            }
            else if (failureKind == HttpFailureKind.StatusCode)
            {
                builder.AppendLine("Server did not return any content in the response.");
            }

            if (isTransient) builder.AppendLine("The failure is classified as transient (the server or the network might be temporarily unavailable).");

            if (retryNoSoonerThan.HasValue) builder.AppendLine($"A new call makes sense no sooner than in {retryNoSoonerThan.Value.TotalSeconds:0.###} s.");

            if (retryAttempts > 0) builder.AppendLine($"There were {retryAttempts} retry attempts made.");
            else builder.AppendLine("No retry attempt has been made.");

            return builder.ToString();
        }
    }
}
