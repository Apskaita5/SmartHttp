using A5Soft.Http.Tests.Infrastructure;
using FluentAssertions;
using System.Net.Http;
using System.Threading.Tasks;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using Xunit;

namespace A5Soft.Http.Tests.Forward
{
    /// <summary>
    /// Group 5: a file forward end to end over real connections (download from one endpoint, upload to another).
    /// </summary>
    public sealed class ForwardWireTests : WireMockTestBase
    {
        [Fact]
        public async Task A_file_is_streamed_from_one_endpoint_to_another()
        {
            var data = Responses.Pattern(500_000);
            Server.Given(Request.Create().WithPath("/source/image.png").UsingGet())
                .RespondWith(Response.Create().WithStatusCode(200)
                    .WithHeader("Content-Type", "image/png")
                    .WithBody(data));
            Server.Given(Request.Create().WithPath("/target").UsingPost())
                .RespondWith(Response.Create().WithStatusCode(201));

            await TestServices.Real().ForwardFileAsync(
                TestServices.Get(Url("/source/image.png")),
                () => new HttpRequestMessage(HttpMethod.Post, Url("/target")),
                new ForwardFileSettings("image/*"));

            var upload = Received("/target").Should().ContainSingle().Which;
            upload.Headers["Content-Type"].Should().Be("image/png");
            upload.Body.Should().Equal(data);
        }
    }
}
