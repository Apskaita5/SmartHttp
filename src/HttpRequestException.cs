using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.Serialization;
using System.Text;

namespace A5Soft.SmartHttp
{
    /// <summary>
    /// Thrown when a request fails for any reason.
    /// </summary>
    public class HttpRequestException : Exception
    {
        /// <summary>
        /// Circut braker exception.
        /// </summary>
        /// <param name="circuitOpenUntil"></param>
        public HttpRequestException(DateTime circuitOpenUntil)
            : base($"Circuit breaker open until {circuitOpenUntil:HH:mm:ss}")
        {
        }

        /// <summary>
        /// Non retrieable HTTP response exception.
        /// </summary>
        /// <param name="endpoint"></param>
        /// <param name="statusCode"></param>
        /// <param name="responseContent"></param>
        /// <param name="start"></param>
        /// <param name="duration"></param>
        public HttpRequestException(string endpoint, int statusCode, string responseContent,
            DateTime start, long duration) : base($"Http request failed at {start:yyyy-MM-dd HH:mm:ss} " +
                $"(duration {(double)duration / Stopwatch.Frequency}). A retry is not possible for the status code.\r\nEndpoint: {endpoint.ToString()}\r\nStatusCode:" +
                $" {statusCode}\r\nResponse content:\r\n{responseContent}")
        {
        }

        /// <summary>
        /// All retries exhausted HTTP response exception.
        /// </summary>
        /// <param name="endpoint"></param>
        /// <param name="statusCode"></param>
        /// <param name="responseContent"></param>
        /// <param name="start"></param>
        /// <param name="duration"></param>
        /// <param name="maxRetries"></param>
        public HttpRequestException(string endpoint, int statusCode, string responseContent,
            DateTime start, long duration, int maxRetries) : base($"Http request failed at {start:yyyy-MM-dd HH:mm:ss} " +
                $"(duration {(double)duration / Stopwatch.Frequency}). All {maxRetries} attempts exhausted." +
                $"\r\nEndpoint: {endpoint.ToString()}\r\nStatusCode:" +
                $" {statusCode}\r\nResponse content:\r\n{responseContent}")
        {
        }

        /// <summary>
        /// Transport exception without response.
        /// </summary>
        /// <param name="endpoint"></param>
        /// <param name="start"></param>
        /// <param name="duration"></param>
        /// <param name="maxRetries"></param>
        /// <param name="ex"></param>
        public HttpRequestException(string endpoint, DateTime start, long duration,
            int maxRetries, Exception ex)
            : base($"Http request failed at {start:yyyy-MM-dd HH:mm:ss} " +
                $"(duration {(double)duration / Stopwatch.Frequency}). No response received. All {maxRetries} attempts exhausted." +
                $"\r\nEndpoint: {endpoint.ToString()}\r\nException: {ex.Message}", ex)
        {
        }

        /// <summary>
        /// Non transport exception without response.
        /// </summary>
        /// <param name="endpoint"></param>
        /// <param name="start"></param>
        /// <param name="duration"></param>
        /// <param name="ex"></param>
        public HttpRequestException(string endpoint, DateTime start, long duration, Exception ex)
            : base($"Http request failed at {start:yyyy-MM-dd HH:mm:ss} " +
                $"(duration {(double)duration / Stopwatch.Frequency}). No response received." +
                $"\r\nEndpoint: {endpoint.ToString()}\r\nException: {ex.Message}", ex)
        {
        }
    }
}
