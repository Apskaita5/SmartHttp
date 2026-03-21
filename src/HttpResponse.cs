using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net.Http;
using System.Text;

namespace A5Soft.SmartHttp
{
    /// <summary>
    /// Encapsulates data returned by an http request.
    /// </summary>
    public class HttpResponse
    {
        #region Constants

        private const string RedirectTagBegin = @"Object moved to <a href=""";
        private const string RedirectTagEnd = @"""";

        #endregion


        /// <summary>
        /// Initializes a new <see cref="HttpResponse"/> instance.
        /// </summary>
        /// <param name="response">a response string (see <see cref="HttpContent.ReadAsStringAsync"/>)</param>
        /// <param name="cookies">cookies set by the http response (if any)</param>
        /// <param name="headers">headers set by the http response (if any)</param>
        /// <param name="statusCode">status code of the http response</param>
        [DebuggerHidden]
        [DebuggerStepThrough]
        public HttpResponse(string response, Dictionary<string, string> cookies,
            Dictionary<string, string> headers, int statusCode)
        {
            Response = response ?? string.Empty;
            Cookies = new ReadOnlyDictionary<string, string>(
                cookies ?? new Dictionary<string, string>());
            Headers = new ReadOnlyDictionary<string, string>(
                headers ?? new Dictionary<string, string>());
            StatusCode = statusCode;
        }


        /// <summary>
        /// A response string (see <see cref="HttpContent.ReadAsStringAsync"/>).
        /// </summary>
        public string Response { get; }

        /// <summary>
        /// Cookies set by the http response.
        /// </summary>
        public ReadOnlyDictionary<string, string> Cookies { get; }

        /// <summary>
        /// Headers set by the http response.
        /// </summary>
        public ReadOnlyDictionary<string, string> Headers { get; }

        /// <summary>
        /// A response status code.
        /// </summary>
        public int StatusCode { get; }


        /// <summary>
        /// Gets a redirect url if the reponse was 302 Found and
        /// the redirect url is specified in the response header Location
        /// or in the response body (pattern object moved to &lt;a href="redirectUrl").
        /// </summary>
        /// <returns>a redirect url if the reponse was 302 Found and
        /// the redirect url is specified in the response header Location
        /// or in the response body (pattern object moved to &lt;a href="redirectUrl")</returns>
        [DebuggerHidden]
        [DebuggerStepThrough]
        public string GetRedirectLocation()
        {
            if (StatusCode != 302) return string.Empty;

            if (Headers.TryGetValue("Location", out var value) &&
                !string.IsNullOrWhiteSpace(value)) return value;

            return GetFirstResponseValueBetween(RedirectTagBegin, RedirectTagEnd);
        }

        /// <summary>
        /// Gets <see cref="Cookies"/> as cloned dictionary.
        /// </summary>
        /// <returns><see cref="Cookies"/> as cloned dictionary</returns>
        [DebuggerHidden]
        [DebuggerStepThrough]
        public Dictionary<string, string> GetCookies()
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in Cookies)
            {
                if (!result.ContainsKey(item.Key)) result.Add(item.Key, item.Value);
            }

            return result;
        }

        /// <summary>
        /// Merges response cookies into an existing cookie dictionary,
        /// i.e. updates existing entries and adds new ones.
        /// </summary>
        /// <param name="currentCookies">existing cookie dictionary to merge response cookies into</param>
        [DebuggerHidden]
        [DebuggerStepThrough]
        public void MergeCookiesInto(Dictionary<string, string> currentCookies)
        {
            if (null == currentCookies) throw new ArgumentNullException(nameof(currentCookies));

            foreach (var item in Cookies)
            {
                if (currentCookies.ContainsKey(item.Key)) currentCookies[item.Key] = item.Value;
                else currentCookies.Add(item.Key, item.Value);
            }
        }

        /// <summary>
        /// Gets a (first) response value located between text fragments <paramref name="startsWith"/>
        /// and <paramref name="endsWith"/>.
        /// </summary>
        /// <param name="startsWith"></param>
        /// <param name="endsWith"></param>
        /// <returns>a (first) response value located between text fragments
        /// <paramref name="startsWith"/> and <paramref name="endsWith"/>
        /// or empty string if no such value</returns>
        [DebuggerHidden]
        [DebuggerStepThrough]
        public string GetFirstResponseValueBetween(string startsWith, string endsWith)
        {
            return GetFirstValueBetween(Response, startsWith, endsWith);
        }

        /// <summary>
        /// Gets all response values located between text fragments <paramref name="startsWith"/>
        /// and <paramref name="endsWith"/>.
        /// </summary>
        /// <param name="startsWith"></param>
        /// <param name="endsWith"></param>
        /// <returns>all response values located between text fragments <paramref name="startsWith"/>
        /// and <paramref name="endsWith"/></returns>
        public List<string> GetResponseValuesBetween(string startsWith, string endsWith)
        {
            return GetValuesBetween(Response, startsWith, endsWith);
        }


        /// <summary>
        /// Gets a (first) response value located between text fragments <paramref name="startsWith"/>
        /// and <paramref name="endsWith"/>.
        /// </summary>
        /// <param name="value">a string to search in</param>
        /// <param name="startsWith"></param>
        /// <param name="endsWith"></param>
        /// <returns>a (first) response value located between text fragments
        /// <paramref name="startsWith"/> and <paramref name="endsWith"/>
        /// or empty string if no such value</returns>
        [DebuggerHidden]
        [DebuggerStepThrough]
        public static string GetFirstValueBetween(string value, string startsWith, string endsWith)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;

            var startsWithIndex = value.IndexOf(startsWith, StringComparison.OrdinalIgnoreCase);

            if (startsWithIndex < 0) return string.Empty;

            var result = value.Substring(startsWithIndex + startsWith.Length);

            result = result.Substring(0, result.IndexOf(endsWith, StringComparison.OrdinalIgnoreCase));

            return result;
        }

        /// <summary>
        /// Gets a (last) response value located between text fragments <paramref name="startsWith"/>
        /// and <paramref name="endsWith"/>.
        /// </summary>
        /// <param name="value">a string to search in</param>
        /// <param name="startsWith"></param>
        /// <param name="endsWith"></param>
        /// <returns>a (last) response value located between text fragments
        /// <paramref name="startsWith"/> and <paramref name="endsWith"/>
        /// or empty string if no such value</returns>
        [DebuggerHidden]
        [DebuggerStepThrough]
        public static string GetLastValueBetween(string value, string startsWith, string endsWith)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;

            var startsWithIndex = value.LastIndexOf(startsWith, StringComparison.OrdinalIgnoreCase);

            if (startsWithIndex < 0) return string.Empty;

            var result = value.Substring(startsWithIndex + startsWith.Length);

            result = result.Substring(0, result.IndexOf(endsWith, StringComparison.OrdinalIgnoreCase));

            return result;
        }

        /// <summary>
        /// Gets all response values located between text fragments <paramref name="startsWith"/>
        /// and <paramref name="endsWith"/>.
        /// </summary>
        /// <param name="value">a string to search in</param>
        /// <param name="startsWith"></param>
        /// <param name="endsWith"></param>
        /// <returns>all response values located between text fragments <paramref name="startsWith"/>
        /// and <paramref name="endsWith"/></returns>
        [DebuggerHidden]
        [DebuggerStepThrough]
        public static List<string> GetValuesBetween(string value, string startsWith, string endsWith)
        {
            var result = new List<string>();

            var current = GetFirstValueBetween(value, startsWith, endsWith);

            if (string.IsNullOrWhiteSpace(current)) return result;

            result.Add(current);

            var remainingString = value.Substring(value.IndexOf(startsWith, StringComparison.OrdinalIgnoreCase)
                + startsWith.Length + current.Length + endsWith.Length);

            result.AddRange(GetValuesBetween(remainingString, startsWith, endsWith));

            return result;
        }
    }
}
