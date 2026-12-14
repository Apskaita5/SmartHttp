using System;
using System.Collections.Generic;

namespace A5Soft.Http.Diagnostics.Context
{
    /// <summary>
    /// A request or response body as captured for logging.
    /// </summary>
    public sealed class HttpBodyInfo
    {
        internal static readonly HttpBodyInfo None = new HttpBodyInfo(HttpBodyKind.None, null, null, null, false,
            Array.Empty<HttpBodyPartInfo>());


        private HttpBodyInfo(HttpBodyKind kind, string contentType, long? length, string text, bool isTruncated,
            IReadOnlyList<HttpBodyPartInfo> parts)
        {
            Kind = kind;
            ContentType = contentType;
            Length = length;
            Text = text;
            IsTruncated = isTruncated;
            Parts = parts;
        }


        /// <summary>
        /// How the body is described.
        /// </summary>
        public HttpBodyKind Kind { get; }

        /// <summary>
        /// The Content-Type of the body (with parameters), if any.
        /// </summary>
        public string ContentType { get; }

        /// <summary>
        /// The full length of the body: in characters for <see cref="HttpBodyKind.Text"/> and
        /// <see cref="HttpBodyKind.Form"/> (also when the text was cut), in bytes (if known) otherwise.
        /// </summary>
        public long? Length { get; }

        /// <summary>
        /// The body text, at most <see cref="HttpLogPolicy.MaxBodyChars"/> characters; null if not text.
        /// </summary>
        public string Text { get; }

        /// <summary>
        /// Whether <see cref="Text"/> was cut to the limit.
        /// </summary>
        public bool IsTruncated { get; }

        /// <summary>
        /// The parts of a multipart body; empty otherwise.
        /// </summary>
        public IReadOnlyList<HttpBodyPartInfo> Parts { get; }


        internal static HttpBodyInfo FromText(HttpBodyKind kind, string text, string contentType, int maxChars)
        {
            if (null == text) return Placeholder(contentType, null);

            var limit = Math.Max(0, maxChars);
            var isTruncated = text.Length > limit;
            return new HttpBodyInfo(kind, contentType, text.Length, isTruncated ? text.Substring(0, limit) : text,
                isTruncated, Array.Empty<HttpBodyPartInfo>());
        }

        /// <summary>
        /// For text that was cut while it was read: <paramref name="length"/> is the full length in characters.
        /// </summary>
        internal static HttpBodyInfo FromCapturedText(HttpBodyKind kind, string text, long length, string contentType)
        {
            return new HttpBodyInfo(kind, contentType, length, text, length > text.Length,
                Array.Empty<HttpBodyPartInfo>());
        }

        internal static HttpBodyInfo Placeholder(string contentType, long? length)
        {
            return new HttpBodyInfo(HttpBodyKind.Placeholder, contentType, length, null, false,
                Array.Empty<HttpBodyPartInfo>());
        }

        internal static HttpBodyInfo Multipart(string contentType, long? length, IReadOnlyList<HttpBodyPartInfo> parts)
        {
            return new HttpBodyInfo(HttpBodyKind.Multipart, contentType, length, null, false,
                parts ?? Array.Empty<HttpBodyPartInfo>());
        }
    }
}
