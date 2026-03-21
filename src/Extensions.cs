using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace A5Soft.SmartHttp
{
    public static class Extensions
    {
        [DebuggerHidden]
        [DebuggerStepThrough]
        internal static async Task<string> ReadContentAsync(this HttpResponseMessage respose, Encoding encoding,
            bool throwOnFailure)
        {
            try
            {
                if (null == encoding)
                {
                    return await respose.Content.ReadAsStringAsync();
                }
                else
                {
                    var bytes = await respose.Content.ReadAsByteArrayAsync();
                    return encoding.GetString(bytes);
                }

            }
            catch (Exception ex)
            {
                if (throwOnFailure) new InvalidOperationException("Failed to read HTTP response content.", ex);
                return string.Empty;
            }
        }

        [DebuggerHidden]
        [DebuggerStepThrough]
        internal static Dictionary<string, string> GetCookies(this HttpResponseMessage response)
        {
            var result = new Dictionary<string, string>();

            if (response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string> cookieValues))
            {
                foreach (var cookieValue in cookieValues)
                {
                    var assignmentPos = cookieValue.IndexOf("=", StringComparison.OrdinalIgnoreCase);
                    if (assignmentPos > 0)
                    {
                        var key = cookieValue.Substring(0, assignmentPos);
                        var terminationPos = cookieValue.IndexOf(";", StringComparison.OrdinalIgnoreCase);
                        string value;
                        if (terminationPos > assignmentPos)
                            value = cookieValue.Substring(assignmentPos + 1,
                                terminationPos - assignmentPos - 1);
                        else value = cookieValue.Substring(assignmentPos + 1);

                        if (!result.ContainsKey(key)) result.Add(key, value);
                    }
                }
            }

            return result;
        }

        [DebuggerHidden]
        [DebuggerStepThrough]
        internal static Dictionary<string, string> GetHeaders(this HttpResponseMessage response)
        {
            var result = new Dictionary<string, string>();

            foreach (var item in response.Headers)
            {
                if (item.Value.Any() && item.Key != "Set-Cookie" && !result.ContainsKey(item.Key))
                {
                    result.Add(item.Key, item.Value.First());
                }
            }

            return result;
        }
    }
}
