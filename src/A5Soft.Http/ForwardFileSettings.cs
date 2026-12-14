using A5Soft.Http.Internal;
using System;
using System.Collections.Generic;
using System.Net.Http.Headers;

namespace A5Soft.Http
{
    /// <summary>
    /// Settings for <see cref="IHttpService.ForwardFileAsync"/>.
    /// </summary>
    public sealed class ForwardFileSettings
    {
        /// <summary>
        /// Creates new forward settings.
        /// </summary>
        public ForwardFileSettings() { }

        /// <summary>
        /// Creates new forward settings with the allowed MIME types specified.
        /// </summary>
        /// <param name="allowedMimeTypes">MIME types the downloaded file may have</param>
        public ForwardFileSettings(params string[] allowedMimeTypes)
        {
            if (null == allowedMimeTypes) return;
            foreach (var mimeType in allowedMimeTypes) AllowedMimeTypes.Add(mimeType);
        }


        /// <summary>
        /// MIME types the downloaded file may have. Matching is case-insensitive
        /// and ignores parameters such as charset. Wildcards "type/*" and "*/*" are supported.
        /// Null or empty for all mime types allowed.
        /// </summary>
        public ISet<string> AllowedMimeTypes { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// MIME type to use when the download response doesn't specify a Content-Type.
        /// It is validated against <see cref="AllowedMimeTypes"/> like any other type.
        /// If null and the download has no Content-Type, the operation fails
        /// with <see cref="HttpFailureKind.ContentType"/>.
        /// </summary>
        public string DefaultMimeType { get; set; }

        /// <summary>
        /// How the file is uploaded (default - <see cref="UploadMode.Raw"/>).
        /// </summary>
        public UploadMode UploadMode { get; set; } = UploadMode.Raw;

        /// <summary>
        /// Form field name of the file part (default - "file").
        /// Used only in the <see cref="UploadMode.Multipart"/> mode.
        /// </summary>
        public string MultipartFieldName { get; set; } = "file";

        /// <summary>
        /// File name of the file part. Used only in the <see cref="UploadMode.Multipart"/> mode.
        /// If null, the name is taken from the download's Content-Disposition header, then from the last
        /// segment of the download URI, and finally defaults to "file". Directory components are always removed.
        /// </summary>
        public string MultipartFileName { get; set; }

        /// <summary>
        /// Options for the download request (expected status codes, retry
        /// policy for download failures, etc.), null for the service defaults.
        /// </summary>
        public IHttpRequestOptions DownloadOptions { get; set; }

        /// <summary>
        /// Options for the upload request (expected status codes, e.g. 201 Created,
        /// retry policy for upload failures, etc.), null for the service defaults.
        /// </summary>
        public IHttpRequestOptions UploadOptions { get; set; }

        /// <summary>
        /// Whether a chunked transfer is allowed when the download has no
        /// Content-Length (e.g. it was decompressed). Default: true. If false, such a download fails with.
        /// </summary>
        public bool AllowChunkedTransfer { get; set; } = true;


        /// <summary>
        /// Validates the settings and takes a snapshot of them, so that changes made
        /// while the operation runs have no effect.
        /// </summary>
        internal ResolvedForwardSettings Resolve()
        {
            var allowed = AllowedMimeTypes.ToValidatedMediaTypeList();
            MediaTypeHeaderValue defaultMediaType = DefaultMimeType.ToMediaTypeHeaderValue();

            if (!Enum.IsDefined(typeof(UploadMode), UploadMode)) throw new ArgumentException(
                $"Unknown upload mode {UploadMode}.", "settings");

            if (UploadMode == UploadMode.Multipart && string.IsNullOrWhiteSpace(MultipartFieldName))
                throw new ArgumentException("A multipart field name is required in the multipart upload mode.",
                    "settings");

            return new ResolvedForwardSettings(allowed, defaultMediaType, UploadMode,
                MultipartFieldName?.Trim(), MultipartFileName, AllowChunkedTransfer);
        }
    }

    /// <summary>
    /// A validated snapshot of <see cref="ForwardFileSettings"/>.
    /// </summary>
    internal sealed class ResolvedForwardSettings
    {
        public ResolvedForwardSettings(IReadOnlyList<string> allowedMimeTypes,
            MediaTypeHeaderValue defaultMediaType, UploadMode uploadMode,
            string multipartFieldName, string multipartFileName, bool allowChunkedTransfer)
        {
            AllowedMimeTypes = allowedMimeTypes;
            DefaultMediaType = defaultMediaType;
            UploadMode = uploadMode;
            MultipartFieldName = multipartFieldName;
            MultipartFileName = multipartFileName;
            AllowChunkedTransfer = allowChunkedTransfer;
        }

        public IReadOnlyList<string> AllowedMimeTypes { get; }

        public MediaTypeHeaderValue DefaultMediaType { get; }

        public UploadMode UploadMode { get; }

        public string MultipartFieldName { get; }

        public string MultipartFileName { get; }

        public bool AllowChunkedTransfer { get; }
    }
}
