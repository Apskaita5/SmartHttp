namespace A5Soft.Http
{
    /// <summary>
    /// Describes why an HTTP call failed (see <see cref="HttpException.FailureKind"/>).
    /// </summary>
    public enum HttpFailureKind
    {
        /// <summary>
        /// The server responded, but with a status code that is not in
        /// <see cref="IHttpRequestOptions.ExpectedOkStatusCodes"/> (after any translation).
        /// </summary>
        StatusCode = 0,

        /// <summary>
        /// The request timed out (<see cref="System.Net.Http.HttpClient.Timeout"/>
        /// or <see cref="IHttpRequestOptions.AttemptTimeout"/>).
        /// </summary>
        Timeout = 1,

        /// <summary>
        /// A network level failure: DNS resolution, refused or reset connection,
        /// connection dropped while reading the response body, etc.
        /// </summary>
        Network = 2,

        /// <summary>
        /// A TLS handshake or server certificate validation failure.
        /// </summary>
        Tls = 3,

        /// <summary>
        /// The response was received, but writing it to the download target failed
        /// (disk full, access denied, path not found, etc.).
        /// </summary>
        Target = 4,

        /// <summary>
        /// The response was received, but its MIME type (Content-Type) is not allowed,
        /// or it is missing and no default is set (see <see cref="ForwardFileSettings"/>).
        /// </summary>
        ContentType = 5,

        /// <summary>
        /// The throttle rejected the request because it could not be sent within
        /// <see cref="IHttpRequestOptions.MaxThrottleWait"/>; nothing was sent
        /// (see <see cref="HttpException.RetryNoSoonerThan"/>).
        /// </summary>
        Throttled = 6
    }
}
