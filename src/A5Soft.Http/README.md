# A5Soft.Http

An `HttpClient` wrapper for .NET Standard 2.1 with no dependencies. It handles what every HTTP caller ends up
writing by hand:

- **Retries** of transient failures (network errors, timeouts, 408/429/5xx) with backoff that respects `Retry-After`.
- **One exception type.** Every HTTP failure is an `HttpException` that tells you whether it is worth retrying later.
- **Timeouts** per attempt and for reading the body. A stalled response doesn't hang forever.
- **Throttling** per host or endpoint: rate, burst, minimum interval, concurrency and priorities. The throttle
  reacts to 429s and rate-limit headers from the server.
- **Streamed downloads** to a file or any stream, and **file forwarding** from one URL to another without buffering
  the whole file.
- **Structured logging**: one context per attempt and per operation, for your own `IHttpLogger`.

## Install

```
dotnet add package A5Soft.Http
```

It runs on .NET Core 3.0+, .NET 5+, Mono 6.4+ and Xamarin. It does not run on .NET Framework.

## Quick start

```csharp
using A5Soft.Http;
using System.Net.Http;
using HttpRequestOptions = A5Soft.Http.HttpRequestOptions; // needed on .NET 5+, see below

try
{
    HttpResponse response = await Http.SendAsync(
        () => Http.NewRequest(HttpMethod.Get, "https://api.example.com/orders/42"));

    string json = response.Response;                // the body as text
    int status = response.StatusCode;
}
catch (HttpException ex) when (ex.IsTransient)
{
    // the server or the network failed; try again later, not sooner than ex.RetryNoSoonerThan
}
catch (HttpException ex)
{
    // a permanent failure: ex.FailureKind, ex.Status, ex.Response (the error body)
}
```

**Pass a factory, not a request.** The lambda runs once per attempt, because an `HttpRequestMessage` can be sent
only once. Create the request content and the `Authorization` header inside it.

## Options

Pass options for a call, or set them once as the service defaults:

```csharp
private static readonly HttpRequestOptions ApiOptions = new HttpRequestOptions
{
    Retries = 2,
    AttemptTimeout = TimeSpan.FromSeconds(15),
    Priority = HttpRequestPriority.Interactive
};

var response = await Http.SendAsync(() => Http.NewRequest(HttpMethod.Get, url), ApiOptions, ct);
```

Options passed to a call **replace** the defaults, they are not merged. Keep option objects in static fields and
don't change them once they are in use.

## Startup configuration

The static `Http` methods use `HttpService.Default`. Configure it once, before the first request:

```csharp
HttpService.ConfigureDefault(new SocketsHttpHandler
{
    UseCookies = false,
    AllowAutoRedirect = false,
    AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
    PooledConnectionLifetime = TimeSpan.FromMinutes(2)
}, new HttpRequestOptions { Retries = 3 });

// HttpThrottleRule is in A5Soft.Http.Diagnostics.Throttling
HttpService.ConfigureThrottling(
    new HttpThrottleRule("orders-api", baseUrl: "https://api.example.com",
        ratePerSecond: 10, burst: 20, maxConcurrency: 4),
    new HttpThrottleRule("any-host", maxConcurrency: 8));
```

A host that needs a special client (a client certificate or a proxy) gets its own `new HttpService(client, options)`.
Create it **once** and keep it for the life of the application. A service created per call runs out of sockets and
forgets what the throttle has learned.

## More

- **Typed results:** `SendAsync<T>(factory, readResponse)` reads the response with your own code, for example JSON
  straight from the stream.
- **Downloads:** `Http.DownloadToFileAsync(factory, path)` writes to `path.partial` and moves the file into place
  only when it is complete.
- **Forwarding:** `ForwardFileAsync(download, upload, settings)` streams a file from one server to another.
- **Testing:** code that takes `IHttpService` can be tested with a service built on a fake `HttpMessageHandler`.

The **[developer guide](https://github.com/Apskaita5/SmartHttp/blob/main/docs/Http-Guide.md)** covers every option,
the exception rules, throttling, logging, recipes and testing.e)` at startup.

## License

GPL-3.0
