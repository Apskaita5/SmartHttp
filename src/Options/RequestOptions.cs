using System.Text;

namespace A5Soft.SmartHttp.Options
{
    /// <summary>
    /// Custom options for an http request.
    /// </summary>
    public class RequestOptions
    {
        /// <summary>
        /// Gets or sets custom max retries for the request (if custom value required).
        /// </summary>
        public int? MaxRetries { get; set; } = null;

        /// <summary>
        /// Gets or sets a value indicating whether to treat a redirect response
        /// <see cref="System.Net.HttpStatusCode.Found"/> as a valid one.
        /// </summary>
        public bool RedirectIsValidResponse { get; set; } = false;

        /// <summary>
        /// Gets or sets the encoding for reading the response body.
        /// </summary>
        public Encoding ResponseEncoding { get; set; } = null;
    }
}
