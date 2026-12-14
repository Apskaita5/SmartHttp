namespace A5Soft.Http.Diagnostics.Context
{
    /// <summary>
    /// What happened to a single request (see <see cref="HttpOutcome.Kind"/>).
    /// </summary>
    public enum HttpOutcomeKind
    {
        /// <summary>
        /// The server answered with an expected status code and the response was processed.
        /// </summary>
        Success = 0,

        /// <summary>
        /// The server answered with a status code that is not expected (after translation).
        /// </summary>
        StatusCode = 1,

        /// <summary>
        /// The request timed out (client timeout, attempt timeout or no data while reading the body).
        /// </summary>
        Timeout = 2,

        /// <summary>
        /// A network level failure (DNS, refused or reset connection, connection dropped while reading).
        /// </summary>
        Network = 3,

        /// <summary>
        /// A TLS handshake or server certificate validation failure.
        /// </summary>
        Tls = 4,

        /// <summary>
        /// The throttle rejected the request because it could not be sent within the maximum throttle wait;
        /// nothing was sent.
        /// </summary>
        Throttled = 5,

        /// <summary>
        /// The response MIME type was not allowed (file forwarding).
        /// </summary>
        ContentType = 6,

        /// <summary>
        /// Writing the response to the download target failed (disk full, access denied, etc.).
        /// </summary>
        Target = 7,

        /// <summary>
        /// The upload of a forwarded file was broken off because the download failed
        /// (see <see cref="HttpOutcome.Cause"/>); not the upload server's fault.
        /// </summary>
        Interrupted = 8,

        /// <summary>
        /// The caller cancelled the operation.
        /// </summary>
        Cancelled = 9
    }
}
