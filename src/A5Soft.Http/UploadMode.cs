namespace A5Soft.Http
{
    /// <summary>
    /// How a file is uploaded (e.g. see <see cref="ForwardFileSettings.UploadMode"/>).
    /// </summary>
    public enum UploadMode
    {
        /// <summary>
        /// The file is the raw request body with the resolved Content-Type.
        /// </summary>
        Raw = 0,

        /// <summary>
        /// The file is a part of a multipart/form-data body.
        /// </summary>
        Multipart = 1
    }
}
