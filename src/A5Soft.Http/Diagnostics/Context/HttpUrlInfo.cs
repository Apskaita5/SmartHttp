using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace A5Soft.Http.Diagnostics.Context
{
    /// <summary>
    /// A request URL split into the parts used for throttling and logging.
    /// </summary>
    public sealed class HttpUrlInfo
    {
        internal static readonly HttpUrlInfo Empty = new HttpUrlInfo(string.Empty, string.Empty,
            string.Empty, string.Empty, Array.Empty<KeyValuePair<string, string>>());

        private readonly string _rawQuery;
        private string _pathTemplate;
        private IReadOnlyList<KeyValuePair<string, string>> _query;


        private HttpUrlInfo(string url, string baseUrl, string path, string pathTemplate,
            IReadOnlyList<KeyValuePair<string, string>> query)
        {
            Url = url;
            BaseUrl = baseUrl;
            Path = path;
            _pathTemplate = pathTemplate;
            _query = query;
        }

        private HttpUrlInfo(string url, string baseUrl, string path, string rawQuery)
        {
            Url = url;
            BaseUrl = baseUrl;
            Path = path;
            _rawQuery = rawQuery;
        }


        /// <summary>
        /// The full URL as sent.
        /// </summary>
        public string Url { get; }

        /// <summary>
        /// Lower case "scheme://host[:port]" (the port only if it is not the default one).
        /// </summary>
        public string BaseUrl { get; }

        /// <summary>
        /// The path (escaped as in the URL), e.g. "/orders/12345".
        /// </summary>
        public string Path { get; }

        /// <summary>
        /// The path with id segments replaced by "{id}", e.g. "/orders/{id}". A segment is an id if it consists
        /// of digits only, is a GUID, or is a hex string of 16 characters or more. A trailing '/' is removed.
        /// </summary>
        public string PathTemplate => _pathTemplate ?? (_pathTemplate = ToPathTemplate(Path));   // on first use

        /// <summary>
        /// The query parameters (unescaped), in their order; a name may occur more than once.
        /// </summary>
        public IReadOnlyList<KeyValuePair<string, string>> Query => _query ?? (_query = ParseQuery(_rawQuery));   // on first use


        /// <inheritdoc />
        public override string ToString() => Url;


        internal static HttpUrlInfo From(Uri uri)
        {
            if (null == uri || !uri.IsAbsoluteUri) return Empty;

            // the path template and the query are calculated on first use: without endpoint rules and a logger
            // they are never needed
            return new HttpUrlInfo(uri.ToString(), ToBaseUrl(uri), uri.AbsolutePath, uri.Query);
        }

        internal static string ToBaseUrl(Uri uri)
        {
            return uri.GetLeftPart(UriPartial.Authority).ToLowerInvariant();
        }

        /// <summary>
        /// Normalizes a base URL given by a user (e.g. "https://Host.com:443/") to the <see cref="BaseUrl"/> form.
        /// </summary>
        internal static string NormalizeBaseUrl(string baseUrl, string paramName)
        {
            if (string.IsNullOrWhiteSpace(baseUrl) || !Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri))
                throw new ArgumentException($"Invalid base URL '{baseUrl}'.", paramName);

            return ToBaseUrl(uri);
        }

        /// <summary>
        /// Normalizes a path template given by a user: a leading '/', no trailing '/'.
        /// </summary>
        internal static string NormalizePathTemplate(string pathTemplate)
        {
            if (string.IsNullOrWhiteSpace(pathTemplate)) return null;

            var result = pathTemplate.Trim();
            if (!result.StartsWith("/", StringComparison.Ordinal)) result = "/" + result;
            if (result.Length > 1) result = result.TrimEnd('/');
            return result.Length < 1 ? "/" : result;
        }

        internal static string ToPathTemplate(string path)
        {
            if (string.IsNullOrEmpty(path)) return "/";

            var segments = path.Split('/').Select(s => IsIdSegment(s) ? "{id}" : s);
            return NormalizePathTemplate(string.Join("/", segments));
        }


        private static bool IsIdSegment(string segment)
        {
            if (string.IsNullOrEmpty(segment)) return false;
            if (segment.All(c => c >= '0' && c <= '9')) return true;
            if (Guid.TryParse(segment, out _)) return true;
            return segment.Length >= 16 && segment.All(IsHexDigit);
        }

        private static bool IsHexDigit(char c)
        {
            return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
        }

        private static IReadOnlyList<KeyValuePair<string, string>> ParseQuery(string query)
        {
            if (string.IsNullOrEmpty(query) || query == "?") return Array.Empty<KeyValuePair<string, string>>();

            var result = new List<KeyValuePair<string, string>>();
            foreach (var pair in query.TrimStart('?').Split('&'))
            {
                if (pair.Length < 1) continue;

                var assignmentPos = pair.IndexOf('=');
                var name = assignmentPos < 0 ? pair : pair.Substring(0, assignmentPos);
                var value = assignmentPos < 0 ? string.Empty : pair.Substring(assignmentPos + 1);
                result.Add(new KeyValuePair<string, string>(Unescape(name), Unescape(value)));
            }

            return result.AsReadOnly();
        }

        private static string Unescape(string value)
        {
            try
            {
                return Uri.UnescapeDataString(value.Replace('+', ' '));
            }
            catch (Exception)
            {
                return value;
            }
        }
    }
}
