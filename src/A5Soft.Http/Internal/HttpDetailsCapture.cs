using A5Soft.Http.Diagnostics.Context;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;

namespace A5Soft.Http.Internal
{
    /// <summary>
    /// Builds <see cref="HttpAttemptDetails"/> for the log: headers, cookies and bodies, with files, streams
    /// and binary data as placeholders. Never consumes a stream and never throws.
    /// </summary>
    internal static class HttpDetailsCapture
    {
        internal static async Task<HttpAttemptDetails> CaptureAsync(HttpRequestMessage request,
            HttpAttemptContext attempt, int maxChars)
        {
            var requestHeaders = ToHeaderDictionary(request.Headers, request.Content?.Headers);
            var requestCookies = ParseCookieHeaders(requestHeaders);
            var requestBody = await CaptureContentAsync(request.Content, maxChars).ConfigureAwait(false);
            var responseBody = CaptureResponseBody(attempt, maxChars);

            return new HttpAttemptDetails(requestHeaders, requestCookies, requestBody, responseBody);
        }

        internal static IReadOnlyDictionary<string, IReadOnlyList<string>> ToHeaderDictionary(HttpHeaders headers,
            HttpHeaders contentHeaders)
        {
            var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            AddHeaders(result, headers);
            AddHeaders(result, contentHeaders);
            return new ReadOnlyDictionary<string, IReadOnlyList<string>>(result);
        }


        private static void AddHeaders(Dictionary<string, IReadOnlyList<string>> target, HttpHeaders source)
        {
            if (null == source) return;

            foreach (var header in source)
            {
                var values = header.Value.ToList();
                if (target.TryGetValue(header.Key, out var existing)) values = existing.Concat(values).ToList();
                target[header.Key] = values.AsReadOnly();
            }
        }

        private static IReadOnlyDictionary<string, string> ParseCookieHeaders(
            IReadOnlyDictionary<string, IReadOnlyList<string>> headers)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);

            if (headers.TryGetValue("Cookie", out var values))
            {
                foreach (var cookie in values.SelectMany(v => v.Split(';')))
                {
                    var assignmentPos = cookie.IndexOf('=');
                    if (assignmentPos <= 0) continue;

                    var name = cookie.Substring(0, assignmentPos).Trim();
                    if (name.Length > 0 && !result.ContainsKey(name))
                        result.Add(name, cookie.Substring(assignmentPos + 1).Trim());
                }
            }

            return new ReadOnlyDictionary<string, string>(result);
        }

        private static HttpBodyInfo CaptureResponseBody(HttpAttemptContext attempt, int maxChars)
        {
            var response = attempt.Response;
            if (null == response) return HttpBodyInfo.None;

            var text = attempt.ResponseBodyText ?? attempt.ErrorResponse;
            if (null != text) return HttpBodyInfo.FromText(HttpBodyKind.Text, text, response.ContentType, maxChars);

            // the body was a stream owned by the caller or a download target
            return HttpBodyInfo.Placeholder(response.ContentType, response.ContentLength);
        }

        private static async Task<HttpBodyInfo> CaptureContentAsync(HttpContent content, int maxChars)
        {
            if (null == content) return HttpBodyInfo.None;

            var contentType = content.Headers.ContentType?.ToString();
            var length = GetLength(content);

            try
            {
                switch (content)
                {
                    case MultipartContent multipart:
                        var parts = new List<HttpBodyPartInfo>();
                        foreach (var part in multipart)
                            parts.Add(await CapturePartAsync(part, maxChars).ConfigureAwait(false));
                        return HttpBodyInfo.Multipart(contentType, length, parts.AsReadOnly());

                    case FormUrlEncodedContent form:
                        var formText = await ReadTextAsync(form, maxChars).ConfigureAwait(false);
                        return HttpBodyInfo.FromCapturedText(HttpBodyKind.Form, formText.Text, formText.Length,
                            contentType);

                    case ByteArrayContent bytes when IsText(content):
                        var text = await ReadTextAsync(bytes, maxChars).ConfigureAwait(false);
                        return HttpBodyInfo.FromCapturedText(HttpBodyKind.Text, text.Text, text.Length, contentType);

                    default:
                        // a stream (e.g. a forwarded file) is never read; binary data is not logged
                        return HttpBodyInfo.Placeholder(contentType, length);
                }
            }
            catch (Exception)
            {
                // e.g. the content was disposed after sending on some runtimes
                return HttpBodyInfo.Placeholder(contentType, length);
            }
        }

        private static async Task<HttpBodyPartInfo> CapturePartAsync(HttpContent part, int maxChars)
        {
            var disposition = part.Headers.ContentDisposition;
            var name = disposition?.Name?.Trim('"');
            var fileName = (disposition?.FileNameStar ?? disposition?.FileName)?.Trim('"');
            var contentType = part.Headers.ContentType?.ToString();
            var length = GetLength(part);

            if (null == fileName && part is ByteArrayContent && (null == part.Headers.ContentType || IsText(part)))
            {
                try
                {
                    var text = await ReadTextAsync(part, maxChars)
                        .ConfigureAwait(false);
                    return new HttpBodyPartInfo(name, null, contentType, text.Length, text.Text,
                        text.Length > text.Text.Length);
                }
                catch (Exception)
                {
                    // fall through to a placeholder
                }
            }

            return new HttpBodyPartInfo(name, fileName, contentType, length, null, false);
        }

        private static bool IsText(HttpContent content)
        {
            var mediaType = content.Headers.ContentType;
            return null != mediaType && mediaType.IsTextual();
        }

        /// <summary>
        /// Reads the text of a buffered content: keeps at most <paramref name="maxChars"/> characters, counts the rest.
        /// The content's stream wraps its byte array (no copy); the text is decoded through a small buffer,
        /// so a large body never exists as a whole string.
        /// </summary>
        private static async Task<(string Text, long Length)> ReadTextAsync(HttpContent content, int maxChars)
        {
            var limit = Math.Max(0, maxChars);
            var stream = await content.ReadAsStreamAsync().ConfigureAwait(false);

            using (var reader = new StreamReader(stream, GetEncoding(content), 
                true, 4096, leaveOpen: true))
            {
                var text = new StringBuilder(Math.Min(limit, 4096));
                var buffer = new char[4096];
                long length = 0;
                int read;
                while ((read = await reader.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
                {
                    if (text.Length < limit) text.Append(buffer, 0, Math.Min(read, limit - text.Length));
                    length += read;
                }

                return (text.ToString(), length);
            }
        }

        private static Encoding GetEncoding(HttpContent content)
        {
            Encoding encoding = Encoding.UTF8;
            var charset = content.Headers.ContentType?.CharSet?.Trim().Trim('"', '\'');
            if (!string.IsNullOrEmpty(charset))
            {
                try
                {
                    encoding = Encoding.GetEncoding(charset);
                }
                catch (ArgumentException)
                {
                    // not relevant for the log: fall back to UTF-8
                }
            }

            return encoding;
        }

        private static long? GetLength(HttpContent content)
        {
            try
            {
                return content.Headers.ContentLength;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
