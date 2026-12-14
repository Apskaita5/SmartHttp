namespace A5Soft.Http.Diagnostics.Context
{
    /// <summary>
    /// Which request of an operation attempt a context describes.
    /// </summary>
    public enum HttpRequestLeg
    {
        /// <summary>
        /// The only request of an attempt (send and download operations).
        /// </summary>
        Single = 0,

        /// <summary>
        /// The download request of a file forwarding attempt.
        /// </summary>
        Download = 1,

        /// <summary>
        /// The upload request of a file forwarding attempt.
        /// </summary>
        Upload = 2
    }
}
