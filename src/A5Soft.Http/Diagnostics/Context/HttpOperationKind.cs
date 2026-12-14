namespace A5Soft.Http.Diagnostics.Context
{
    /// <summary>
    /// The kind of an http operation (a single call to the http service).
    /// </summary>
    public enum HttpOperationKind
    {
        /// <summary>
        /// IHttpService.SendAsync: the response is read as a string.
        /// </summary>
        Send = 0,

        /// <summary>
        /// <see cref="IHttpService.SendAsync{T}"/>: the response is read by a custom method.
        /// </summary>
        SendCustom = 1,

        /// <summary>
        /// <see cref="IHttpService.DownloadAsync"/>: the response is copied to a target stream.
        /// </summary>
        Download = 2,

        /// <summary>
        /// <see cref="IHttpService.ForwardFileAsync"/>: a download is uploaded in a single streaming pass.
        /// </summary>
        Forward = 3
    }
}
