using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

namespace A5Soft.Http.Tests.Infrastructure
{
    /// <summary>
    /// Responses for <see cref="FakeHandler"/> scripts.
    /// </summary>
    public static class Responses
    {
        public static HttpResponseMessage Text(HttpStatusCode status, string body = "",
            string contentType = "text/plain; charset=utf-8")
        {
            var content = new ByteArrayContent(Encoding.UTF8.GetBytes(body ?? string.Empty));
            if (null != contentType) content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
            return new HttpResponseMessage(status) { Content = content };
        }

        public static HttpResponseMessage Ok(string body = "ok") => Text(HttpStatusCode.OK, body);

        public static HttpResponseMessage Status(int status, string body = "")
            => Text((HttpStatusCode)status, body);

        /// <summary>
        /// A response whose body is the stream given; the length is announced only if specified.
        /// </summary>
        public static HttpResponseMessage Stream(Stream body, string contentType = "application/octet-stream",
            long? contentLength = null, HttpStatusCode status = HttpStatusCode.OK)
        {
            var content = new StreamContent(body);
            if (null != contentType) content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
            if (contentLength.HasValue) content.Headers.ContentLength = contentLength;
            return new HttpResponseMessage(status) { Content = content };
        }

        /// <summary>
        /// A complete binary response with a known length.
        /// </summary>
        public static HttpResponseMessage Bytes(byte[] body, string contentType = "application/octet-stream")
        {
            var content = new ByteArrayContent(body);
            if (null != contentType) content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }

        public static HttpResponseMessage WithRetryAfter(this HttpResponseMessage response, TimeSpan delay)
        {
            response.Headers.RetryAfter = new RetryConditionHeaderValue(delay);
            return response;
        }

        public static HttpResponseMessage WithHeader(this HttpResponseMessage response, string name, string value)
        {
            if (!response.Headers.TryAddWithoutValidation(name, value))
                response.Content.Headers.TryAddWithoutValidation(name, value);
            return response;
        }

        /// <summary>
        /// Test data: a deterministic byte pattern.
        /// </summary>
        public static byte[] Pattern(int length)
        {
            var result = new byte[length];
            for (var i = 0; i < length; i++) result[i] = (byte)(i * 31 % 251);
            return result;
        }
    }
}
