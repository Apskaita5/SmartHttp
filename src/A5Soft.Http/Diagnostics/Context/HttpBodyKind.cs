namespace A5Soft.Http.Diagnostics.Context
{
    /// <summary>
    /// How a request or response body is described in <see cref="HttpBodyInfo"/>.
    /// </summary>
    public enum HttpBodyKind
    {
        /// <summary>
        /// There is no body.
        /// </summary>
        None = 0,

        /// <summary>
        /// The body is text (<see cref="HttpBodyInfo.Text"/>).
        /// </summary>
        Text = 1,

        /// <summary>
        /// The body is application/x-www-form-urlencoded text (<see cref="HttpBodyInfo.Text"/>).
        /// </summary>
        Form = 2,

        /// <summary>
        /// The body is multipart (<see cref="HttpBodyInfo.Parts"/>).
        /// </summary>
        Multipart = 3,

        /// <summary>
        /// The body is not captured (a file, a stream or binary data): only its type and length are known.
        /// </summary>
        Placeholder = 4
    }
}
