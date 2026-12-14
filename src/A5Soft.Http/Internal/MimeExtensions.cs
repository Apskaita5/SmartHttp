using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Headers;

namespace A5Soft.Http.Internal
{
    /// <summary>
    /// Extension (helper) methods for working with MIME types.
    /// </summary>
    internal static class MimeExtensions
    {
        /// <summary>
        /// Gets the MIME type to upload the file with: the download's Content-Type or the default;
        /// null (with the reason) if it is missing or not allowed.
        /// </summary>
        internal static MediaTypeHeaderValue ResolveMediaType(this MediaTypeHeaderValue received,
            MediaTypeHeaderValue defaultMediaType, IEnumerable<string> allowedMimeTypes, out string rejection)
        {
            var candidate = string.IsNullOrWhiteSpace(received?.MediaType) ? defaultMediaType : received;

            if (null == candidate)
            {
                rejection = "The download response has no Content-Type and no default MIME type is set.";
                return null;
            }

            if (!allowedMimeTypes.IsAllowed(candidate.MediaType))
            {
                rejection = $"MIME type '{candidate.MediaType}' is not allowed (allowed: {string.Join(", ", allowedMimeTypes)}).";
                return null;
            }

            rejection = null;
            return MediaTypeHeaderValue.Parse(candidate.ToString());
        }

        internal static bool IsTextual(this MediaTypeHeaderValue mediaType)
        {
            var value = mediaType?.MediaType;
            if (string.IsNullOrWhiteSpace(value)) return true;

            value = value.ToLowerInvariant();
            return value.StartsWith("text/", StringComparison.Ordinal)
                || value.EndsWith("json", StringComparison.Ordinal)
                || value.EndsWith("xml", StringComparison.Ordinal)
                || value == "application/x-www-form-urlencoded";
        }

        internal static bool IsAllowed(this IEnumerable<string> allowedMimeTypes, string mediaType)
        {
            var normalized = NormalizeMimeType(mediaType);
            if (null == normalized || normalized.StartsWith("*", StringComparison.Ordinal)
                || normalized.EndsWith("/*", StringComparison.Ordinal)) return false;

            if (!allowedMimeTypes.Any()) return true;

            var type = normalized.Substring(0, normalized.IndexOf('/'));

            foreach (var pattern in allowedMimeTypes)
            {
                if (pattern == "*/*" || pattern == normalized) return true;
                if (pattern.EndsWith("/*", StringComparison.Ordinal)
                    && pattern.Substring(0, pattern.Length - 2) == type) return true;
            }

            return false;
        }

        internal static MediaTypeHeaderValue ToMediaTypeHeaderValue(this string mediaType)
        {
            MediaTypeHeaderValue result = null;

            if (!string.IsNullOrWhiteSpace(mediaType) &&
                (!MediaTypeHeaderValue.TryParse(mediaType.Trim(), out result)
                || null == NormalizeMimeType(result.MediaType)
                || result.MediaType.Contains("*")))
                throw new ArgumentException(
                    $"Invalid MIME type '{mediaType}' (a default MIME type must be a concrete type, not a wildcard).",
                    nameof(mediaType));

            return result;
        }

        internal static IReadOnlyList<string> ToValidatedMediaTypeList(this IEnumerable<string> mimeTypes)
        {
            var result = new List<string>();

            foreach (var raw in mimeTypes)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;

                var normalized = NormalizeMimeType(raw);
                if (!MediaTypeHeaderValue.TryParse(raw.Trim(), out _)
                    || null == normalized) throw new ArgumentException(
                    $"Invalid MIME type '{raw}'.", nameof(mimeTypes));

                if (!result.Contains(normalized)) result.Add(normalized);
            }

            return result;
        }


        /// <summary>
        /// Gets "type/subtype" in lower case without parameters, or null if the value is not
        /// a valid MIME type or pattern.
        /// </summary>
        private static string NormalizeMimeType(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;

            var parametersStart = value.IndexOf(';');
            if (parametersStart >= 0) value = value.Substring(0, parametersStart);
            value = value.Trim().ToLowerInvariant();

            var slash = value.IndexOf('/');
            if (slash <= 0 || slash == value.Length - 1 || value.IndexOf('/', slash + 1) >= 0) return null;

            var type = value.Substring(0, slash);
            var subtype = value.Substring(slash + 1);
            if (type == "*" && subtype != "*") return null;
            if (type.Trim().Length != type.Length || subtype.Trim().Length != subtype.Length) return null;

            return value;
        }
    }
}
