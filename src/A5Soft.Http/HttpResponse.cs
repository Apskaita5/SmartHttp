using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net.Http;
using System.Net;
using System.Globalization;
using System.Net.Http.Headers;

namespace A5Soft.Http
{
    /// <summary>
    /// Encapsulates data returned by an http request.
    /// </summary>
    public class HttpResponse
    {
        #region Constants

        private const string RedirectTagBegin = @"Object moved to <a href=""";
        private const string RedirectTagEnd = @"""";
        private const string SetCookieHeader = "Set-Cookie";

        private static readonly int[] RedirectStatusCodes = { 301, 302, 303, 307, 308 };

        #endregion


        /// <summary>
        /// Serialization constructor.
        /// </summary>
        /// <param name="response">A response string</param>
        /// <param name="cookies">Cookies set by the http response (excluding the deleted ones, see <see cref="DeletedCookies"/>)</param>
        /// <param name="deletedCookies">Names of the cookies that the http response deleted (Max-Age &lt;= 0 or Expires in the past).</param>
        /// <param name="headers">Headers set by the http response (including content headers, case insensitive names);
        /// the first value only, Set-Cookie excluded (see <see cref="Cookies"/>).</param>
        /// <param name="allHeaders">All headers set by the http response with all their values
        /// (including content headers and Set-Cookie, case insensitive names).</param>
        /// <param name="statusCode">A response status code as returned by the server.</param>
        /// <param name="translatedStatusCode">A response status code after translation by the request options
        /// (equals <see cref="StatusCode"/> if not translated).</param>
        public HttpResponse(string response, IReadOnlyDictionary<string, string> cookies,
            IReadOnlyList<string> deletedCookies, IReadOnlyDictionary<string, string> headers,
            IReadOnlyDictionary<string, IReadOnlyList<string>> allHeaders, int statusCode, int translatedStatusCode)
        {
            Response = response ?? string.Empty;
            Cookies = new ReadOnlyDictionary<string, string>(cookies?.ToDictionary(c => c.Key, c => c.Value,
                StringComparer.Ordinal) ?? new Dictionary<string, string>(StringComparer.Ordinal));
            DeletedCookies = (deletedCookies ?? Array.Empty<string>()).ToList().AsReadOnly();
            Headers = new ReadOnlyDictionary<string, string>(headers?.ToDictionary(h => h.Key, h => h.Value,
                StringComparer.OrdinalIgnoreCase) ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
            AllHeaders = new ReadOnlyDictionary<string, IReadOnlyList<string>>(allHeaders?.ToDictionary(h => h.Key,
                h => h.Value ?? (IReadOnlyList<string>)Array.Empty<string>(), StringComparer.OrdinalIgnoreCase)
                ?? new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase));
            StatusCode = statusCode;
            TranslatedStatusCode = translatedStatusCode;
        }

        internal HttpResponse(HttpResponseMessage response, string body, HttpStatusCode translatedStatus)
        {
            var headers = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            AddHeaders(headers, response.Headers);
            if (null != response.Content) AddHeaders(headers, response.Content.Headers);

            headers.TryGetValue(SetCookieHeader, out var setCookieValues);
            ParseSetCookieHeaders(setCookieValues, out var cookies, out var deletedCookies);

            var firstValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var header in headers)
            {
                if (header.Value.Count > 0 && !header.Key.Equals(SetCookieHeader, StringComparison.OrdinalIgnoreCase))
                    firstValues[header.Key] = header.Value[0];
            }

            Response = body ?? string.Empty;
            Cookies = new ReadOnlyDictionary<string, string>(cookies);
            DeletedCookies = deletedCookies.AsReadOnly();
            AllHeaders = new ReadOnlyDictionary<string, IReadOnlyList<string>>(headers);
            Headers = new ReadOnlyDictionary<string, string>(firstValues);
            StatusCode = (int)response.StatusCode;
            TranslatedStatusCode = (int)translatedStatus;
        }


        /// <summary>
        /// A response string.
        /// </summary>
        public string Response { get; }

        /// <summary>
        /// Cookies set by the http response (excluding the deleted ones, see <see cref="DeletedCookies"/>).
        /// </summary>
        public ReadOnlyDictionary<string, string> Cookies { get; }

        /// <summary>
        /// Names of the cookies that the http response deleted (Max-Age &lt;= 0 or Expires in the past).
        /// </summary>
        public IReadOnlyList<string> DeletedCookies { get; }

        /// <summary>
        /// Headers set by the http response (including content headers, case insensitive names);
        /// the first value only, Set-Cookie excluded (see <see cref="Cookies"/>).
        /// </summary>
        public ReadOnlyDictionary<string, string> Headers { get; }

        /// <summary>
        /// All headers set by the http response with all their values
        /// (including content headers and Set-Cookie, case insensitive names).
        /// </summary>
        public IReadOnlyDictionary<string, IReadOnlyList<string>> AllHeaders { get; }

        /// <summary>
        /// A response status code as returned by the server.
        /// </summary>
        public int StatusCode { get; }

        /// <summary>
        /// A response status code after translation by the request options
        /// (equals <see cref="StatusCode"/> if not translated).
        /// </summary>
        public int TranslatedStatusCode { get; }


        /// <summary>
        /// Gets all values of the header specified (case insensitive);
        /// an empty list if the response has no such header.
        /// </summary>
        /// <param name="headerName">a name of the header to get the values for</param>
        /// <returns>all values of the header specified</returns>
        public IReadOnlyList<string> GetHeaderValues(string headerName)
        {
            if (string.IsNullOrEmpty(headerName)) throw new ArgumentNullException(nameof(headerName));

            return AllHeaders.TryGetValue(headerName, out var values) ? values : Array.Empty<string>();
        }

        /// <summary>
        /// Gets a redirect url if the response was a redirect (301, 302, 303, 307 or 308) and
        /// the redirect url is specified in the response header Location
        /// or in the response body (pattern object moved to &lt;a href="redirectUrl").
        /// </summary>
        /// <returns>a redirect url or an empty string if the response is not a redirect
        /// or the redirect url is not found</returns>
        public string GetRedirectLocation()
        {
            if (!RedirectStatusCodes.Contains(StatusCode)) return string.Empty;

            if (Headers.TryGetValue("Location", out var value) &&
                !string.IsNullOrWhiteSpace(value)) return value;

            return GetFirstResponseValueBetween(RedirectTagBegin, RedirectTagEnd);
        }

        /// <summary>
        /// Gets <see cref="Cookies"/> as cloned dictionary (case-sensitive names).
        /// </summary>
        /// <returns><see cref="Cookies"/> as cloned dictionary</returns>
        public Dictionary<string, string> GetCookies()
        {
            return new Dictionary<string, string>(Cookies, StringComparer.Ordinal);
        }

        /// <summary>
        /// Merges response cookies into an existing cookie dictionary,
        /// i.e. removes deleted entries, updates existing entries and adds new ones.
        /// </summary>
        /// <param name="currentCookies">existing cookie dictionary to merge response cookies into</param>
        public void MergeCookiesInto(Dictionary<string, string> currentCookies)
        {
            if (null == currentCookies) throw new ArgumentNullException(nameof(currentCookies));

            foreach (var name in DeletedCookies) currentCookies.Remove(name);

            foreach (var item in Cookies) currentCookies[item.Key] = item.Value;
        }

        /// <summary>
        /// Gets a (first) response value located between text fragments <paramref name="startsWith"/>
        /// and <paramref name="endsWith"/>.
        /// </summary>
        /// <param name="startsWith">a text fragment before the value</param>
        /// <param name="endsWith">a text fragment after the value</param>
        /// <returns>a (first) response value located between text fragments
        /// <paramref name="startsWith"/> and <paramref name="endsWith"/>
        /// or empty string if no such value</returns>
        public string GetFirstResponseValueBetween(string startsWith, string endsWith)
        {
            return GetFirstValueBetween(Response, startsWith, endsWith);
        }

        /// <summary>
        /// Gets all response values located between text fragments <paramref name="startsWith"/>
        /// and <paramref name="endsWith"/>.
        /// </summary>
        /// <param name="startsWith">a text fragment before the value</param>
        /// <param name="endsWith">a text fragment after the value</param>
        /// <returns>all response values located between text fragments <paramref name="startsWith"/>
        /// and <paramref name="endsWith"/></returns>
        public List<string> GetResponseValuesBetween(string startsWith, string endsWith)
        {
            return GetValuesBetween(Response, startsWith, endsWith);
        }


        /// <summary>
        /// Gets the first value located between text fragments <paramref name="startsWith"/>
        /// and <paramref name="endsWith"/> (case insensitive search).
        /// </summary>
        /// <returns>the value or an empty string if either fragment is not found</returns>
        public static string GetFirstValueBetween(string value, string startsWith, string endsWith)
        {
            ValidateDelimiters(startsWith, endsWith);
            if (string.IsNullOrEmpty(value)) return string.Empty;

            var startIndex = value.IndexOf(startsWith, StringComparison.OrdinalIgnoreCase);
            return TryGetValueAt(value, startIndex, startsWith, endsWith, out var result, out _)
                ? result : string.Empty;
        }

        /// <summary>
        /// Gets the last value located between text fragments <paramref name="startsWith"/>
        /// and <paramref name="endsWith"/> (case insensitive search).
        /// </summary>
        /// <returns>the value or an empty string if either fragment is not found</returns>
        public static string GetLastValueBetween(string value, string startsWith, string endsWith)
        {
            ValidateDelimiters(startsWith, endsWith);
            if (string.IsNullOrEmpty(value)) return string.Empty;

            var startIndex = value.LastIndexOf(startsWith, StringComparison.OrdinalIgnoreCase);
            return TryGetValueAt(value, startIndex, startsWith, endsWith, out var result, out _)
                ? result : string.Empty;
        }

        /// <summary>
        /// Gets all values located between text fragments <paramref name="startsWith"/>
        /// and <paramref name="endsWith"/> (case insensitive search), empty values included.
        /// </summary>
        /// <returns>all values found</returns>
        public static List<string> GetValuesBetween(string value, string startsWith, string endsWith)
        {
            ValidateDelimiters(startsWith, endsWith);

            var result = new List<string>();
            if (string.IsNullOrEmpty(value)) return result;

            var searchFrom = 0;
            while (searchFrom < value.Length)
            {
                var startIndex = value.IndexOf(startsWith, searchFrom, StringComparison.OrdinalIgnoreCase);
                if (!TryGetValueAt(value, startIndex, startsWith, endsWith, out var current, out var nextIndex))
                    break;

                result.Add(current);
                searchFrom = nextIndex;
            }

            return result;
        }


        private static bool TryGetValueAt(string value, int startIndex, string startsWith, string endsWith,
            out string result, out int nextIndex)
        {
            result = string.Empty;
            nextIndex = -1;

            if (startIndex < 0) return false;

            var valueStart = startIndex + startsWith.Length;
            var endIndex = value.IndexOf(endsWith, valueStart, StringComparison.OrdinalIgnoreCase);
            if (endIndex < 0) return false;

            result = value.Substring(valueStart, endIndex - valueStart);
            nextIndex = endIndex + endsWith.Length;
            return true;
        }

        private static void ValidateDelimiters(string startsWith, string endsWith)
        {
            if (string.IsNullOrEmpty(startsWith)) throw new ArgumentNullException(nameof(startsWith));
            if (string.IsNullOrEmpty(endsWith)) throw new ArgumentNullException(nameof(endsWith));
        }

        private static void AddHeaders(Dictionary<string, IReadOnlyList<string>> target, HttpHeaders source)
        {
            foreach (var header in source)
            {
                var values = (IReadOnlyList<string>)(header.Value as string[] ?? header.Value.ToArray());
                if (target.TryGetValue(header.Key, out var existing))
                    values = existing.Concat(values).ToList();
                target[header.Key] = values;
            }
        }

        internal static void ParseSetCookieHeaders(IEnumerable<string> setCookieValues,
            out Dictionary<string, string> cookies, out List<string> deletedCookies)
        {
            cookies = new Dictionary<string, string>(StringComparer.Ordinal);
            deletedCookies = new List<string>();

            if (null == setCookieValues) return;

            foreach (var setCookie in setCookieValues)
            {
                if (string.IsNullOrWhiteSpace(setCookie)) continue;

                var parts = setCookie.Split(';');
                var assignmentPos = parts[0].IndexOf('=');
                if (assignmentPos <= 0) continue;

                var name = parts[0].Substring(0, assignmentPos).Trim();
                var value = parts[0].Substring(assignmentPos + 1).Trim();
                if (name.Length < 1) continue;

                if (IsExpiredCookie(parts))
                {
                    cookies.Remove(name);
                    if (!deletedCookies.Contains(name)) deletedCookies.Add(name);
                    continue;
                }

                deletedCookies.Remove(name);
                if (!cookies.ContainsKey(name)) cookies.Add(name, value);
            }
        }

        private static bool IsExpiredCookie(string[] parts)
        {
            DateTimeOffset? expires = null;

            for (var i = 1; i < parts.Length; i++)
            {
                var attribute = parts[i];
                var assignmentPos = attribute.IndexOf('=');
                if (assignmentPos < 0) continue;

                var key = attribute.Substring(0, assignmentPos).Trim();
                var value = attribute.Substring(assignmentPos + 1).Trim();

                if (key.Equals("Max-Age", StringComparison.OrdinalIgnoreCase))
                {
                    // Max-Age takes precedence over Expires
                    if (long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture,
                        out var maxAge)) return maxAge <= 0;
                }
                else if (key.Equals("Expires", StringComparison.OrdinalIgnoreCase)
                    && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces, out var date))
                {
                    expires = date;
                }
            }

            return expires.HasValue && expires.Value <= DateTimeOffset.UtcNow;
        }
    }
}