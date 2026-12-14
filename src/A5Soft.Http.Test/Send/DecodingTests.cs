using A5Soft.Http.Tests.Infrastructure;
using FluentAssertions;
using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using Xunit;

namespace A5Soft.Http.Tests.Send
{
    /// <summary>
    /// Group 1: decoding the response body (charset, byte order marks, forced encoding).
    /// </summary>
    public sealed class DecodingTests : WireMockTestBase
    {
        private const string LithuanianText = "Žalgiris, ąčęėįšųūž";


        private void Serve(string path, byte[] body, string contentType, int status = 200)
        {
            var response = Response.Create().WithStatusCode(status).WithBody(body);
            if (null != contentType) response = response.WithHeader("Content-Type", contentType);
            Server.Given(Request.Create().WithPath(path).UsingGet()).RespondWith(response);
        }

        private Task<HttpResponse> GetAsync(string path, IHttpRequestOptions options = null)
        {
            return TestServices.Real(options).SendAsync(TestServices.Get(Url(path)));
        }


        [Fact]
        public async Task The_declared_charset_is_used()
        {
            var latin1 = Encoding.GetEncoding("iso-8859-1");
            Serve("/latin1", latin1.GetBytes("Café"), "text/plain; charset=iso-8859-1");

            (await GetAsync("/latin1")).Response.Should().Be("Café");
        }

        [Theory]
        [InlineData("text/plain")]
        [InlineData("text/plain; charset=none")]
        [InlineData("text/plain; charset=NONE")]
        [InlineData("application/json")]
        public async Task No_charset_means_UTF8(string contentType)
        {
            Serve("/text", Encoding.UTF8.GetBytes(LithuanianText), contentType);

            (await GetAsync("/text")).Response.Should().Be(LithuanianText);
        }

        [Fact]
        public async Task A_quoted_charset_is_accepted()
        {
            Serve("/quoted", Encoding.UTF8.GetBytes(LithuanianText), "text/plain; charset=\"utf-8\"");

            (await GetAsync("/quoted")).Response.Should().Be(LithuanianText);
        }

        [Fact]
        public async Task An_unknown_charset_on_a_success_throws()
        {
            Serve("/unknown", Encoding.UTF8.GetBytes("abc"), "text/plain; charset=x-no-such-charset");

            Func<Task> act = () => GetAsync("/unknown");

            var ex = (await act.Should().ThrowAsync<InvalidOperationException>()).Which;
            ex.Message.Should().Contain("x-no-such-charset").And.Contain(Url("/unknown"));
        }

        [Fact]
        public async Task An_unknown_charset_on_an_error_falls_back_to_UTF8()
        {
            Serve("/unknown-error", Encoding.UTF8.GetBytes(LithuanianText), "text/plain; charset=x-no-such-charset",
                500);

            Func<Task> act = () => GetAsync("/unknown-error");

            var ex = (await act.Should().ThrowAsync<HttpException>()).Which;
            ex.Status.Should().Be(500);
            ex.Response.Should().Be(LithuanianText);
        }

        [Theory]
        [InlineData("utf-8")]
        [InlineData("utf-16")]
        [InlineData("utf-16BE")]
        [InlineData("utf-32")]
        public async Task A_byte_order_mark_selects_the_encoding(string encodingName)
        {
            var encoding = Encoding.GetEncoding(encodingName);
            var body = encoding.GetPreamble().Concat(encoding.GetBytes(LithuanianText)).ToArray();
            Serve("/bom", body, "text/plain");

            (await GetAsync("/bom")).Response.Should().Be(LithuanianText);
        }

        [Fact]
        public async Task A_byte_order_mark_wins_over_the_declared_charset()
        {
            var body = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(LithuanianText)).ToArray();
            Serve("/bom-vs-charset", body, "text/plain; charset=utf-8");

            (await GetAsync("/bom-vs-charset")).Response.Should().Be(LithuanianText);
        }

        [Fact]
        public async Task A_forced_encoding_overrides_the_charset()
        {
            var utf8 = Encoding.UTF8.GetBytes("Café");
            Serve("/forced", utf8, "text/plain; charset=utf-8");
            var options = TestServices.Options();
            options.ResponseEncoding = Encoding.GetEncoding("iso-8859-1");

            (await GetAsync("/forced", options)).Response.Should().Be(Encoding.GetEncoding("iso-8859-1").GetString(utf8));
        }

        [Fact]
        public async Task A_forced_encoding_skips_its_own_preamble()
        {
            var body = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("abc")).ToArray();
            Serve("/forced-bom", body, "text/plain");
            var options = TestServices.Options();
            options.ResponseEncoding = Encoding.UTF8;

            (await GetAsync("/forced-bom", options)).Response.Should().Be("abc");
        }

        [Fact]
        public async Task An_empty_body_gives_an_empty_string()
        {
            Server.Given(Request.Create().WithPath("/empty").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(204));

            (await GetAsync("/empty")).Response.Should().BeEmpty();
        }

        [Fact]
        public async Task A_large_body_is_decoded_completely()
        {
            var text = string.Concat(Enumerable.Repeat(LithuanianText + "\n", 50_000));
            Serve("/large", Encoding.UTF8.GetBytes(text), "text/plain; charset=utf-8");

            (await GetAsync("/large")).Response.Should().Be(text);
        }
    }
}
