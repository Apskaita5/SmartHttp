namespace A5Soft.Http.Diagnostics.Context
{
    /// <summary>
    /// A part of a multipart body as captured for logging.
    /// </summary>
    public sealed class HttpBodyPartInfo
    {
        internal HttpBodyPartInfo(string name, string fileName, string contentType, long? length, string text,
            bool isTruncated)
        {
            Name = name;
            FileName = fileName;
            ContentType = contentType;
            Length = length;
            Text = text;
            IsTruncated = isTruncated;
        }


        /// <summary>
        /// The form field name of the part, if any.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// The file name of a file part; null for other parts.
        /// </summary>
        public string FileName { get; }

        /// <summary>
        /// Whether the part is a file (its content is never captured).
        /// </summary>
        public bool IsFile => null != FileName;

        /// <summary>
        /// The Content-Type of the part, if any.
        /// </summary>
        public string ContentType { get; }

        /// <summary>
        /// The full length of the part: in characters if <see cref="Text"/> is set, in bytes (if known) otherwise.
        /// </summary>
        public long? Length { get; }

        /// <summary>
        /// The text of a text part, at most <see cref="HttpLogPolicy.MaxBodyChars"/> characters;
        /// null for files, streams and binary parts.
        /// </summary>
        public string Text { get; }

        /// <summary>
        /// Whether <see cref="Text"/> was cut to the limit.
        /// </summary>
        public bool IsTruncated { get; }
    }
}
