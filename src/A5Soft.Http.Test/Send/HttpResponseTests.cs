using A5Soft.Http.Tests.Infrastructure;
using FluentAssertions;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace A5Soft.Http.Tests.Send
{
    /// <summary>
    /// Group 1: what <see cref="HttpResponse"/> makes of the response (cookies, headers, text helpers).
    /// </summary>
    public sealed class HttpResponseTests
    {
        private static Task<HttpResponse> SendAsync(System.Func<System.Net.Http.HttpResponseMessage> respond)
        {
            var handler = new FakeHandler(request => respond());
            return TestServices.With(handler).SendAsync(TestServices.Get("http://cookies.test/"));
        }


        [Fact]
        public async Task Set_cookie_headers_give_cookies_and_deleted_cookies()
        {
            var response = await SendAsync(() =>
            {
                var message = Responses.Ok();
                message.Headers.Add("Set-Cookie", new[]
                {
                    "session=abc; Path=/; HttpOnly",
                    "old=; Max-Age=0",
                    "older=x; Expires=Thu, 01 Jan 1970 00:00:00 GMT"
                });
                return message;
            });

            response.Cookies.Should().ContainKey("session").WhoseValue.Should().Be("abc");
            response.Cookies.Should().HaveCount(1);
            response.DeletedCookies.Should().BeEquivalentTo("old", "older");
        }

        [Fact]
        public async Task Cookies_merge_into_a_cookie_jar()
        {
            var response = await SendAsync(() =>
            {
                var message = Responses.Ok();
                message.Headers.Add("Set-Cookie", new[] { "session=new", "old=; Max-Age=0" });
                return message;
            });
            var jar = new Dictionary<string, string> { ["session"] = "stale", ["old"] = "1", ["keep"] = "2" };

            response.MergeCookiesInto(jar);

            jar.Should().BeEquivalentTo(new Dictionary<string, string> { ["session"] = "new", ["keep"] = "2" });
        }

        [Fact]
        public async Task Repeated_headers_keep_all_values()
        {
            var response = await SendAsync(() =>
            {
                var message = Responses.Ok();
                message.Headers.Add("X-Multi", new[] { "one", "two" });
                return message;
            });

            response.GetHeaderValues("X-Multi").Should().Equal("one", "two");
            response.Headers["X-Multi"].Should().Be("one");
            response.Headers.Should().NotContainKey("Set-Cookie");
        }

        [Fact]
        public void Values_between_delimiters_are_found()
        {
            const string html = "<td>1</td><td>2</td><TD>3</TD>";

            HttpResponse.GetValuesBetween(html, "<td>", "</td>").Should().Equal("1", "2", "3");
            HttpResponse.GetFirstValueBetween(html, "<td>", "</td>").Should().Be("1");
            HttpResponse.GetLastValueBetween(html, "<td>", "</td>").Should().Be("3");
            HttpResponse.GetFirstValueBetween(html, "<th>", "</th>").Should().BeEmpty();
        }
    }
}
