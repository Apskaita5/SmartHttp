using A5Soft.Http.Diagnostics.Context;
using A5Soft.Http.Diagnostics.Throttling;
using A5Soft.Http.Tests.Infrastructure;
using FluentAssertions;
using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace A5Soft.Http.Tests.StaticApi
{
    /// <summary>
    /// The tests of <see cref="HttpService.Default"/> change global state: they never run in parallel
    /// with any other test.
    /// </summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public sealed class StaticApiCollection
    {
        public const string Name = "HttpService.Default";
    }

    /// <summary>
    /// Group 8: the static configuration and the static <see cref="Http"/> methods.
    /// </summary>
    [Collection(StaticApiCollection.Name)]
    public sealed class StaticApiTests : IDisposable
    {
        private const string Host = "http://static.test";


        /// <summary>
        /// Every test leaves a fresh default service behind (no rules, no advisors, a plain handler).
        /// </summary>
        public void Dispose() => HttpService.ConfigureDefault(TestServices.RealHandler());


        [Fact]
        public void The_default_service_is_created_once()
        {
            HttpService.Default.Should().NotBeNull().And.BeSameAs(HttpService.Default);
        }

        [Fact]
        public async Task ConfigureDefault_replaces_the_service_behind_the_static_methods()
        {
            var before = HttpService.Default;
            var handler = new FakeHandler(request => Responses.Ok("from the configured handler"));

            HttpService.ConfigureDefault(handler, TestServices.Options());
            var response = await TestServices.Get(Host + "/").SendAsync();

            HttpService.Default.Should().NotBeSameAs(before);
            response.Response.Should().Be("from the configured handler");
            handler.Count.Should().Be(1);
        }

        [Fact]
        public async Task ConfigureDefault_accepts_a_client()
        {
            var handler = new FakeHandler(request => Responses.Ok("via client"));

            HttpService.ConfigureDefault(new HttpClient(handler), TestServices.Options());

            (await TestServices.Get(Host + "/").SendAsync()).Response.Should().Be("via client");
        }

        [Fact]
        public async Task The_configured_default_options_apply_to_static_calls()
        {
            var handler = new FakeHandler((request, number) => number == 1 ? Responses.Status(503) : Responses.Ok());

            HttpService.ConfigureDefault(handler, TestServices.Options(retries: 1));
            await TestServices.Get(Host + "/").SendAsync();

            handler.Count.Should().Be(2);
        }

        [Fact]
        public void ConfigureDefault_rejects_null()
        {
            Action withHandler = () => HttpService.ConfigureDefault((HttpMessageHandler)null);
            Action withClient = () => HttpService.ConfigureDefault((HttpClient)null);

            withHandler.Should().Throw<ArgumentNullException>();
            withClient.Should().Throw<ArgumentNullException>();
        }

        [Fact]
        public async Task ConfigureThrottling_applies_rules_and_null_removes_them()
        {
            var handler = new FakeHandler(request => Responses.Ok());
            HttpService.ConfigureDefault(handler, TestServices.Options());

            HttpService.ConfigureThrottling(new HttpThrottleRule("static", minInterval: TimeSpan.FromMilliseconds(400)));
            await TestServices.Get(Host + "/1").SendAsync();
            await TestServices.Get(Host + "/2").SendAsync();

            HttpService.ConfigureThrottling((IHttpThrottleRuleProvider)null);
            await Task.Delay(450);                                   // the last spacing has passed
            await TestServices.Get(Host + "/3").SendAsync();
            await TestServices.Get(Host + "/4").SendAsync();

            var requests = handler.Requests;
            (requests[1].ArrivedAt - requests[0].ArrivedAt).Should().BeGreaterThan(TimeSpan.FromMilliseconds(350));
            (requests[3].ArrivedAt - requests[2].ArrivedAt).Should().BeLessThan(TimeSpan.FromMilliseconds(300));
        }

        [Fact]
        public async Task ConfigureThrottleAdvisor_sets_and_removes_an_advisor_for_a_host()
        {
            var handler = new FakeHandler(request => Responses.Ok());
            HttpService.ConfigureDefault(handler, TestServices.Options());
            var advisor = new CountingAdvisor();

            HttpService.ConfigureThrottleAdvisor(Host, advisor);
            await TestServices.Get(Host + "/1").SendAsync();
            await TestServices.Get(Host + "/2").SendAsync();
            HttpService.ConfigureThrottleAdvisor(Host, null);
            await TestServices.Get(Host + "/3").SendAsync();

            advisor.Calls.Should().Be(2);
        }

        [Fact]
        public void ConfigureThrottleAdvisor_rejects_an_invalid_base_URL()
        {
            Action act = () => HttpService.ConfigureThrottleAdvisor("not a url", new CountingAdvisor());

            act.Should().Throw<ArgumentException>();
        }

        [Fact]
        public async Task The_static_download_and_custom_read_use_the_default_service()
        {
            var data = Responses.Pattern(10_000);
            var handler = new FakeHandler(request => Responses.Bytes(data));
            HttpService.ConfigureDefault(handler, TestServices.Options());
            var target = new MemoryStream();

            await TestServices.Get(Host + "/file").DownloadAsync(ct => Task.FromResult<Stream>(target));
            var length = await TestServices.Get(Host + "/file").SendAsync(async (response, ct) =>
                (await response.Content.ReadAsByteArrayAsync()).Length);

            target.ToArray().Should().Equal(data);
            length.Should().Be(data.Length);
        }

        [Fact]
        public async Task The_static_download_to_file_uses_the_default_service()
        {
            var data = Responses.Pattern(10_000);
            HttpService.ConfigureDefault(new FakeHandler(request => Responses.Bytes(data)), TestServices.Options());

            using (var directory = new TempDirectory())
            {
                var path = directory.File("static.bin");
                await TestServices.Get(Host + "/file").DownloadToFileAsync(path);

                File.ReadAllBytes(path).Should().Equal(data);
            }
        }

        [Fact]
        public async Task The_static_forward_uses_the_default_service()
        {
            var data = Responses.Pattern(10_000);
            byte[] uploaded = null;
            var handler = new FakeHandler(async (request, number, ct) =>
            {
                if (request.Method == HttpMethod.Get) return Responses.Bytes(data, "application/pdf");
                uploaded = await request.Content.ReadAsByteArrayAsync();
                return Responses.Status(201);
            });
            HttpService.ConfigureDefault(handler, TestServices.Options());

            await TestServices.Get(Host + "/file.pdf").ForwardFileAsync(
                () => new HttpRequestMessage(HttpMethod.Post, Host + "/upload"), new ForwardFileSettings("application/pdf"));

            uploaded.Should().Equal(data);
        }


        private sealed class CountingAdvisor : IHttpThrottleAdvisor
        {
            private int _calls;

            public int Calls => Volatile.Read(ref _calls);

            public HttpThrottleAdvice Advise(HttpAttemptContext attempt, HttpThrottleSnapshot keyState)
            {
                Interlocked.Increment(ref _calls);
                return HttpThrottleAdvice.None;
            }
        }
    }
}
