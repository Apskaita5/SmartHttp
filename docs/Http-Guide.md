# A5Soft.Http developer guide

A5Soft.Http is a configurable HTTP helper for .NET applications. It wraps `HttpClient` and adds the things every
production HTTP caller ends up writing by hand: retries with backoff, uniform error reporting, timeouts for slow
or stalled servers, client-side throttling that obeys the server's rate limits, streaming downloads, file
forwarding from one server to another, and structured logging of every request.

This guide is for developers who **use** the library in an application. It explains what to call, how to
configure it and what happens when something goes wrong.

## Contents

1. [Overview](#1-overview)
2. [Quick start](#2-quick-start)
3. [Ground rules](#3-ground-rules)
4. [Request options](#4-request-options)
5. [Sending requests](#5-sending-requests)
6. [Reading responses](#6-reading-responses)
7. [Errors and retries](#7-errors-and-retries)
8. [Timeouts and cancellation](#8-timeouts-and-cancellation)
9. [Downloads](#9-downloads)
10. [File forwarding](#10-file-forwarding)
11. [Throttling](#11-throttling)
12. [Logging and diagnostics](#12-logging-and-diagnostics)
13. [Recipes](#13-recipes)
14. [Testing your code](#14-testing-your-code)
15. [Known limitations](#15-known-limitations)

---

## 1. Overview

**Target:** the library targets .NET Standard 2.1, so it runs on .NET Core 3.0+, .NET 5+ and Mono-based runtimes
(Xamarin, Unity). It has no NuGet dependencies.

**What it does for you:**

| Feature | What you get |
|---|---|
| Retries | Transient failures (5xx, 408, 429, network errors, timeouts) are retried with exponential backoff and jitter; `Retry-After` is obeyed. |
| Uniform errors | Every failure is one exception type, `HttpException`, with a `FailureKind`, the status code, the error body and a hint when to try again. |
| Timeouts | A per-attempt timeout and an idle timeout that catches a server that stops sending in the middle of a body. |
| Throttling | Per-host (or per-endpoint) limits: rate, burst, minimum interval, concurrency; pauses when the server says so (429, `Retry-After`, rate-limit headers). |
| Downloads | Streamed to any stream or to a file; a failed download never leaves a truncated file. |
| File forwarding | Download from one URL and upload to another in a single streaming pass, with MIME type checks. |
| Logging | Structured data about every attempt and every operation, for monitoring and for analysing a server's behaviour. |

**Three concepts appear everywhere:**

- **The service** (`HttpService`, interface `IHttpService`) executes requests. It owns an `HttpClient` and the
  throttling state. There is a ready-made one, `HttpService.Default`, which the static `Http` methods use.
- **The request options** (`HttpRequestOptions`, interface `IHttpRequestOptions`) say *how* to execute:
  how many retries, which status codes are success, timeouts, throttle waits, the logger. A service has default
  options; any call can pass its own.
- **An operation and its attempts.** One call (for example `SendAsync`) is an *operation*. Each time a request is
  actually sent (the first try and every retry) is an *attempt*. You never deal with them directly unless you log
  (section 12) or write a custom retry policy (section 7).

**Namespaces:**

| Namespace | Contents |
|---|---|
| `A5Soft.Http` | `Http` (static methods), `HttpService`, `HttpRequestOptions`, `HttpResponse`, `HttpException`, `ForwardFileSettings`, enums |
| `A5Soft.Http.Diagnostics` | `IHttpLogger`, `HttpLogPolicy`, `IHttpRetryPolicy`, `DefaultHttpRetryPolicy` |
| `A5Soft.Http.Diagnostics.Context` | The data passed to loggers, retry policies and advisors (`HttpAttemptContext`, `HttpOperationContext`, `HttpOutcome`, ...) |
| `A5Soft.Http.Diagnostics.Throttling` | `HttpThrottleRule`, rule providers, `IHttpThrottleAdvisor`, `ServerSignalsThrottleAdvisor` |

> **On .NET 5 and later, add an alias.** `System.Net.Http` has a type named `HttpRequestOptions` too (since .NET 5).
> A file that has both `using System.Net.Http;` and `using A5Soft.Http;` gets a compile error (CS0104, ambiguous
> reference) wherever it says `HttpRequestOptions`. Add this line next to the other `using` directives of such files:
>
> ```csharp
> using HttpRequestOptions = A5Soft.Http.HttpRequestOptions;
> ```
>
> All snippets in this guide assume the alias.

---

## 2. Quick start

The shortest useful program: get a page, read it, handle a failure.

```csharp
using A5Soft.Http;
using System;
using System.Net.Http;
using System.Threading.Tasks;
using HttpRequestOptions = A5Soft.Http.HttpRequestOptions;     // see section 1

public static class QuickStart
{
    public static async Task RunAsync()
    {
        try
        {
            HttpResponse response = await Http.SendAsync(
                () => Http.NewRequest(HttpMethod.Get, "https://api.example.com/orders/42"));

            Console.WriteLine(response.StatusCode);        // 200
            Console.WriteLine(response.Response);          // the body as a string
        }
        catch (HttpException ex)
        {
            // every failure ends up here: a status code that is not success, a network error,
            // a timeout... after the retries have been used up
            Console.WriteLine($"{ex.FailureKind} {ex.Status}: {ex.Response}");
        }
    }
}
```

Three things to notice:

1. **You pass a request *factory*, not a request.** `() => Http.NewRequest(...)` is a lambda that creates a new
   `HttpRequestMessage`. The library calls it for every attempt, because a request message (and its content)
   can be sent only once. The library also disposes the messages, so don't keep references to them.
2. **`Http.SendAsync` is an extension method** on `Func<HttpRequestMessage>`, so you can also write
   `factory.SendAsync()`. All static `Http` methods use `HttpService.Default`.
3. **Failures are exceptions, after the retries.** A 503 is retried up to 3 times by default; you only see the
   `HttpException` when the last attempt fails too. A 404 is not retried.

A POST with a JSON body works the same way; create the content inside the factory:

```csharp
HttpResponse created = await Http.SendAsync(() =>
{
    var request = Http.NewRequest(HttpMethod.Post, "https://api.example.com/orders");
    request.Content = new StringContent("{\"item\":\"book\",\"quantity\":2}", Encoding.UTF8, "application/json");
    return request;
});
```

---

## 3. Ground rules

### 3.1 Services are singletons

Every `HttpService` holds an `HttpClient` (with its connection pool) and its own throttling state.

- **Never create a service per call or per operation.** Each new `HttpClient` opens new connections, and closed
  connections stay in `TIME_WAIT` for minutes: under load the machine runs out of sockets. A new service also
  starts with an empty throttle, so it doesn't know that the server asked you to slow down.
- **Use `HttpService.Default`** (through the static `Http` methods, or directly) for almost everything.
- **Create your own service only for a host that needs a special client**: a client certificate, a proxy, a
  different handler or timeout. Create it once and keep it for the life of the application (a static field,
  or a singleton in your DI container).

```csharp
public static class PartnerApi
{
    // a special client for one host: a client certificate; created once
    public static readonly HttpService Service = CreateService();

    private static HttpService CreateService()
    {
        var handler = new HttpClientHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            ClientCertificateOptions = ClientCertificateOption.Manual
        };
        handler.ClientCertificates.Add(new X509Certificate2("partner.pfx", "certificate password"));

        return new HttpService(new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) },
            new HttpRequestOptions { Retries = 2 });
    }
}
```

### 3.2 Configure once, at startup

Configuration that applies to all hosts is set once when the application starts, before the first request:

| Method | Sets |
|---|---|
| `HttpService.ConfigureDefault(handler or client, defaultOptions, throttleRules, throttleAdvisors)` | Replaces the default service: its handler or client, default options, throttle rules and advisors. |
| `HttpService.ConfigureThrottling(rules)` | The throttle rules of the default service (section 11). |
| `HttpService.ConfigureThrottleAdvisor(baseUrl, advisor)` | A throttle advisor for one host of the default service (section 11). |

A typical startup on .NET 5+:

```csharp
public static class HttpStartup
{
    public static void Configure()
    {
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            // pick up DNS changes: recycle pooled connections every 2 minutes
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        };

        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(100) };
        client.DefaultRequestHeaders.ExpectContinue = true;   // Expect: 100-continue for all requests

        HttpService.ConfigureDefault(client, new HttpRequestOptions
        {
            Retries = 3,
            Logger = new JsonLinesHttpLogger("logs/http.jsonl")   // see section 12
        });

        HttpService.ConfigureThrottling(
            new HttpThrottleRule("catalog", baseUrl: "https://catalog.example.com", ratePerSecond: 5));
    }
}
```

`ConfigureDefault` replaces the default service with a new one, so call it before configuring throttling and
advisors, and before any request is made.

**If you don't configure anything**, the built-in default service uses an `HttpClientHandler` with GZip/Deflate
decompression, without a cookie container and without following redirects, `HttpClient.Timeout` of 100 s, and
the default request options (section 4). On Mono it also limits the connection lifetime and raises the
connection limit per server, so that DNS changes are picked up there too.

### 3.3 Your handler must decompress

`Http.NewRequest` asks servers for compressed responses (`Accept-Encoding: gzip, deflate`). If you supply your
own handler or client, set `AutomaticDecompression = GZip | Deflate` on it; otherwise response strings and
downloaded files contain compressed bytes. (On .NET 5 see also [deflate](#151-deflate-on-net-5).)

### 3.4 Thread safety

Services are thread-safe and meant to be used from many threads at once. Request options are read by every
request that uses them, from many threads: configure an options object once and don't change it afterwards.
For a variation, make a copy with `Clone()` (section 4).

---

## 4. Request options

`HttpRequestOptions` holds every setting of a call. The service has default options (set by
`ConfigureDefault` or the `HttpService` constructor); any call can pass its own:

```csharp
var patient = new HttpRequestOptions { Retries = 5, MaxRetryDelay = TimeSpan.FromMinutes(1) };

HttpResponse response = await Http.SendAsync(
    () => Http.NewRequest(HttpMethod.Get, "https://slow.example.com/report"), patient);
```

> **Options passed to a call replace the service defaults; they are not merged.** If your defaults set a logger
> and a call passes `new HttpRequestOptions { Retries = 5 }`, that call has no logger. To change one setting,
> start from a copy of the defaults:

```csharp
var defaults = (HttpRequestOptions)HttpService.Default.DefaultOptions;   // as configured at startup
var noRetries = defaults.Clone();
noRetries.Retries = 0;
```

Keep such variations in static fields, created once, rather than cloning per call.

### 4.1 All settings

| Property | Default | Meaning |
|---|---|---|
| `Retries` | 3 | Retry attempts after the first one (0–10). |
| `RetryPolicy` | `DefaultHttpRetryPolicy` | Decides whether and when to retry (section 7.4). |
| `MaxRetryDelay` | 30 s | The longest wait before a retry. If the server asks for longer (`Retry-After`), the call fails instead, with `RetryNoSoonerThan` set. |
| `RespectRetryAfter` | true | Wait at least as long as the server's `Retry-After` before a retry. |
| `ExpectedOkStatusCodes` | 200–299 | Status codes that are success. Anything else fails the attempt. |
| `TransientStatusCodes` | 408, 429, 500, 502, 503, 504 | Failure status codes that are retried. Empty: never retry on a status code. |
| `RetryNonIdempotentRequests` | true | Retry POST/PATCH after a network failure or timeout (the server may have processed the first one). Status code failures are retried regardless. |
| `StatusCodeTranslations` | none | A map "received code → actual code" (section 5.7). |
| `StatusCodeTranslator` | none | A function that translates a status code based on the response body (section 5.7). |
| `TransientExceptionClassifier` | none | Overrides which network exceptions are transient (section 7.5). |
| `AttemptTimeout` | none | A time limit for one attempt, including reading the body (section 8). |
| `ReadIdleTimeout` | 60 s | Fails a streamed body read that receives no data for this long (section 8). |
| `MaxThrottleWait` | 90 s | The longest a request may wait in the throttle queue; null: no limit (section 11). |
| `ThrottleRejectMode` | `WhenCertain` | When a waiting request is rejected (section 11.4). |
| `Priority` | `Normal` | The request's priority in the throttle queue: `Interactive`, `Normal`, `Background`. |
| `ResponseEncoding` | none | Forces the encoding used to read text responses (section 6.2). |
| `MaxErrorResponseLength` | 2048 | How many characters of an error body go into the `HttpException` message (the full body is in `HttpException.Response`). |
| `Logger` | none | Receives data about every attempt and operation; none: no logging and no log data collected (section 12). |

Setting `ExpectedOkStatusCodes` to null or an empty list restores 200–299; setting `TransientStatusCodes` to null
restores the default list.

---

## 5. Sending requests

### 5.1 Creating requests

`Http.NewRequest(method, url)` creates a request with browser-like headers: a Chrome-like `User-Agent`,
`Accept-Encoding: gzip, deflate`, `Accept-Language`, `Cache-Control: max-age=0` and `Connection: keep-alive`.
That suits web pages and most APIs. For an API that doesn't care, a plain `new HttpRequestMessage(method, url)`
works too (the handler still adds `Accept-Encoding` for the decompression it supports).

Helpers that return the request, so they chain:

```csharp
Func<HttpRequestMessage> factory = () => Http.NewRequest(HttpMethod.Get, "https://shop.example.com/cart")
    .AddCookies(new Dictionary<string, string> { ["session"] = "abc123", ["lang"] = "lt" })
    .AddOriginHeader("https://shop.example.com")
    .AddCustomHeader("X-Request-Id", Guid.NewGuid().ToString());
```

`AddCustomHeader` adds a request header, or a content header if the name is one (`Content-Language`, for
example); a content header needs the content to be set first.

An `Authorization` header is set the usual way:

```csharp
Func<HttpRequestMessage> factory = () =>
{
    var request = Http.NewRequest(HttpMethod.Get, "https://api.example.com/me");
    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TokenStore.Current);
    return request;
};
```

Because the factory runs for every attempt, a retry picks up a token that was refreshed in the meantime.

### 5.2 Request bodies

Create the content inside the factory, so that every attempt gets a fresh one:

```csharp
// JSON
Func<HttpRequestMessage> json = () => new HttpRequestMessage(HttpMethod.Post, "https://api.example.com/orders")
{
    Content = new StringContent(JsonSerializer.Serialize(new { item = "book", quantity = 2 }),
        Encoding.UTF8, "application/json")
};

// an HTML form
Func<HttpRequestMessage> form = () => new HttpRequestMessage(HttpMethod.Post, "https://example.com/login")
{
    Content = new Dictionary<string, string> { ["user"] = "jonas", ["password"] = "secret" }
        .ToFormUrlEncodedContent()
};

// a file upload with form fields
Func<HttpRequestMessage> upload = () => new HttpRequestMessage(HttpMethod.Post, "https://files.example.com/upload")
{
    Content = new MultipartFormDataContent
    {
        { new StringContent("invoices"), "folder" },
        { new StreamContent(File.OpenRead("invoice.pdf")), "file", "invoice.pdf" }
    }
};
```

### 5.3 Sending and getting a string

`SendAsync` reads the whole response into memory as a string (`HttpResponse`, section 6). Use it for pages,
JSON you parse afterwards, small files.

```csharp
HttpResponse page = await Http.SendAsync(() => Http.NewRequest(HttpMethod.Get, "https://example.com/"));
```

The service methods take the same arguments, so the same call through a service of your own is
`PartnerApi.Service.SendAsync(factory, options, ct)`.

### 5.4 Reading the response yourself

`SendAsync<T>` passes the response to your method as soon as the headers arrive, so you can read the body as a
stream, for example to deserialize JSON without building a string first:

```csharp
Order order = await Http.SendAsync(
    () => Http.NewRequest(HttpMethod.Get, "https://api.example.com/orders/42"),
    async (response, token) =>
    {
        using (var stream = await response.Content.ReadAsStreamAsync())
        {
            return await JsonSerializer.DeserializeAsync<Order>(stream, cancellationToken: token);
        }
    });
```

Rules for the reader method:

- It is called only for an expected (success) status code; failures are handled by the library as usual.
- It may be called once per attempt: a network error while reading the body is retried like any other.
- Don't dispose the response (the library does), and use only the token you are given: any other
  `OperationCanceledException` is reported as a timeout.
- `HttpClient.Timeout` doesn't cover reading the body here. `ReadIdleTimeout` and `AttemptTimeout` do (section 8).

### 5.5 Success status codes

By default 200–299 are success. To accept others, set `ExpectedOkStatusCodes`:

```csharp
var notFoundIsFine = new HttpRequestOptions
{
    ExpectedOkStatusCodes = new[] { HttpStatusCode.OK, HttpStatusCode.NotFound }
};

HttpResponse response = await Http.SendAsync(
    () => Http.NewRequest(HttpMethod.Get, "https://api.example.com/users/jonas"), notFoundIsFine);
bool exists = response.StatusCode == 200;
```

### 5.6 Redirects

The built-in default service doesn't follow redirects: a 3xx is returned as a failure. To handle them yourself,
make the 3xx codes success and read the location:

```csharp
var redirectsAreFine = new HttpRequestOptions
{
    ExpectedOkStatusCodes = new[]
    {
        HttpStatusCode.OK, HttpStatusCode.MovedPermanently, HttpStatusCode.Found,
        HttpStatusCode.SeeOther, HttpStatusCode.TemporaryRedirect, (HttpStatusCode)308
    }
};

HttpResponse response = await Http.SendAsync(
    () => Http.NewRequest(HttpMethod.Get, "https://example.com/old-page"), redirectsAreFine);
string next = response.GetRedirectLocation();   // the Location header, or "" if not a redirect
```

`GetRedirectLocation` also understands the old ASP.NET "Object moved to here" body. If you'd rather follow
redirects automatically, configure a handler with `AllowAutoRedirect = true` (section 3.2).

### 5.7 Status code translation

Some servers send the wrong status code: a 500 that really is a timeout, a 403 that means "too many requests", a
200 whose body says "error". Translation tells the library what the server meant, so retries and throttling work
correctly. There are two kinds:

- **`StatusCodeTranslations`**: a fixed map, applied to every response as soon as it arrives.
- **`StatusCodeTranslator`**: a function of the status code and the body, applied to responses that are read as a
  string (`SendAsync`, and the upload of a file forward) and only when the status code is a success.

```csharp
var legacyApi = new HttpRequestOptions
{
    // this server answers 509 when we are too fast: that is throttling
    StatusCodeTranslations = new Dictionary<HttpStatusCode, HttpStatusCode>
    {
        [(HttpStatusCode)509] = (HttpStatusCode)429
    },
    // ...and sometimes 200 with an error page
    StatusCodeTranslator = (status, body) =>
        body.Contains("rate limit exceeded") ? (HttpStatusCode)429
        : body.Contains("<title>Maintenance</title>") ? HttpStatusCode.ServiceUnavailable
        : (HttpStatusCode?)null
};
```

> **Map every server-specific throttling signal to 429.** The library treats as throttling a 429, a 503 that
> carries instructions (`Retry-After`, or rate-limit headers with no requests left) and any response with an
> exhausted rate-limit budget (section 11.5). A 503 without instructions is an ordinary transient failure; translate
> it to 429 if, for that server, it always means "too fast". Keep 429 and 503 in `TransientStatusCodes`.

`HttpResponse.StatusCode` and `HttpException.Status` keep the code the server sent; `TranslatedStatusCode` /
`TranslatedStatus` hold the translation.

---

## 6. Reading responses

### 6.1 HttpResponse

`SendAsync` returns an `HttpResponse`:

| Member | Contents |
|---|---|
| `Response` | The body as a string (never null). |
| `StatusCode`, `TranslatedStatusCode` | The code the server sent and the code after translation. |
| `Headers` | The first value of every header (response and content headers), case-insensitive names, without `Set-Cookie`. |
| `AllHeaders`, `GetHeaderValues(name)` | All values of every header. |
| `Cookies` | Cookies set by the server (`Set-Cookie`), name → value. |
| `DeletedCookies` | Names of cookies the server deleted (expired `Expires`, or `Max-Age` of 0 or less). |
| `GetCookies()` | A modifiable copy of `Cookies`. |
| `MergeCookiesInto(jar)` | Applies the server's changes to your cookie dictionary: removes deleted cookies, adds and updates the rest. |
| `GetRedirectLocation()` | The redirect target of a 3xx response (section 5.6). |
| `GetFirstResponseValueBetween(start, end)`, `GetResponseValuesBetween(start, end)` | Text between two delimiters in the body (case-insensitive), for simple scraping. |

```csharp
HttpResponse response = await Http.SendAsync(() => Http.NewRequest(HttpMethod.Get, "https://example.com/products"));

string title = response.GetFirstResponseValueBetween("<title>", "</title>");
List<string> prices = response.GetResponseValuesBetween("<span class=\"price\">", "</span>");
string requestId = response.Headers.TryGetValue("X-Request-Id", out var id) ? id : null;
```

The same helpers exist as static methods for any string: `HttpResponse.GetFirstValueBetween`,
`GetLastValueBetween` and `GetValuesBetween`.

### 6.2 How text is decoded

The body is decoded with these rules, in order:

1. If `ResponseEncoding` is set, it is used (a byte order mark of that encoding is skipped).
2. A byte order mark (UTF-8, UTF-16 LE/BE, UTF-32 LE/BE) selects the encoding.
3. The `charset` of the `Content-Type` header is used.
4. No charset, or `charset=none`: UTF-8.

**An unknown charset** fails a successful response with `InvalidOperationException` (not `HttpException`: it is a
configuration problem, and retrying doesn't help). An error response falls back to UTF-8, so the error text still
reaches `HttpException.Response`.

.NET Core and .NET 5+ know only Unicode encodings, ASCII and Latin-1 out of the box. If you call servers that
answer in `windows-1257`, `iso-8859-13` and similar, register the code page provider once at startup (the library
doesn't do it for you):

```csharp
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
```

Or force the encoding for that server:

```csharp
var baltic = new HttpRequestOptions { ResponseEncoding = Encoding.GetEncoding(1257) };
```

(`Encoding.GetEncoding(1257)` itself needs the code page provider; any other `Encoding` instance works as well.)

---

## 7. Errors and retries

### 7.1 What a call can throw

| Exception | When |
|---|---|
| `HttpException` | The request failed after all retries: a status code that is not success, a network error, a timeout, a throttle rejection, a rejected MIME type, a failure to write a download. |
| `OperationCanceledException` | You cancelled the call through its `CancellationToken`. Never retried. |
| `ArgumentException`, `ArgumentNullException` | Invalid arguments, e.g. invalid `ForwardFileSettings`. |
| `InvalidOperationException` | A programming or configuration error: a request factory returned null, an unknown charset in a successful response, a forward that can't be uploaded as configured. |
| Anything else | Exceptions thrown by your own callbacks (request factory, response reader) are passed through unchanged. |

So a typical call site catches `HttpException` and lets the rest through.

### 7.2 HttpException

`HttpException` derives from `HttpRequestException`, so existing `catch (HttpRequestException)` blocks keep
working.

| Property | Contents |
|---|---|
| `FailureKind` | What went wrong (table below). |
| `Url` | The URL of the request that failed (for a file forward: the download's or the upload's). |
| `Status`, `TranslatedStatus` | The status code received and after translation; null if there was no response. |
| `Response` | The error body (up to 1 MB), decoded as text; null if there was none. |
| `IsTransient` | Whether the failure is likely to go away by itself (worth trying again later). |
| `RetryAttempts` | How many retries were made before giving up. |
| `RetryNoSoonerThan` | When a new call makes sense, relative to now: from `Retry-After`, an exhausted rate limit, a throttle pause. Null if not known or not transient. |
| `InnerException` | The network exception, if any. |
| `Message` | A readable summary of all of the above, with up to `MaxErrorResponseLength` characters of the body. |

| `FailureKind` | Meaning | Transient? |
|---|---|---|
| `StatusCode` | The server answered with a status code that is not success. | If it is in `TransientStatusCodes` |
| `Timeout` | The attempt timed out (`AttemptTimeout`, `HttpClient.Timeout`, `ReadIdleTimeout`). | Yes |
| `Network` | The connection failed: refused, reset, DNS, a broken body. | Mostly (section 7.3) |
| `Tls` | The TLS handshake or the server certificate failed. | No |
| `Throttled` | The request was not sent: the throttle couldn't admit it within `MaxThrottleWait`. | Yes, but not retried automatically |
| `ContentType` | A file forward rejected the download's MIME type. | No |
| `Target` | A download couldn't be written to the target stream or file. | No |

A typical handler:

```csharp
try
{
    await Http.SendAsync(() => Http.NewRequest(HttpMethod.Post, "https://api.example.com/sync"));
}
catch (HttpException ex) when (ex.IsTransient)
{
    // the server or the network is having trouble: try again later
    var delay = ex.RetryNoSoonerThan ?? TimeSpan.FromMinutes(5);
    SyncScheduler.ScheduleRetry(delay);
}
catch (HttpException ex) when (ex.Status == 401)
{
    throw new UnauthorizedAccessException("The API key was rejected.", ex);
}
```

### 7.3 What is transient

- **Status codes:** those in `TransientStatusCodes` (default 408, 429, 500, 502, 503, 504), after translation.
- **Timeouts:** always transient.
- **Network errors:** transient when the cause is temporary: connection refused, reset or aborted, host or network
  unreachable, DNS failure (`HostNotFound`, `TryAgain`), an interrupted body. TLS and certificate failures, and
  "not supported" errors (an unsupported URL scheme, an invalid proxy), are not transient.
- **Throttle rejections** are transient, but are not retried automatically: waiting longer is exactly what the
  throttle refused to do. Use `RetryNoSoonerThan` to decide when to call again.
- **MIME type rejections and target write failures** are not transient.

### 7.4 The default retry policy

`DefaultHttpRetryPolicy` retries a failed attempt when all of these hold:

1. the failure is transient and not a throttle rejection or a cancellation;
2. fewer than `Retries` retries have been made;
3. it is not a network failure or timeout of a non-idempotent request (POST, PATCH...) while
   `RetryNonIdempotentRequests` is off;
4. the server's `Retry-After` (if `RespectRetryAfter` is on) is not longer than `MaxRetryDelay`.

The wait before retry *n* is 1 s × 2<sup>n−1</sup> with ±20 % jitter (about 1 s, 2 s, 4 s, 8 s...), at least the
server's `Retry-After`, at most `MaxRetryDelay`. The wait happens in the throttle queue (section 11), so a retry
also respects the host's limits and pauses.

### 7.5 Changing what is retried

To stop retrying on a status code, leave it out of `TransientStatusCodes`. To retry more or less, change
`Retries`. For anything else, write a retry policy. The easiest way is to derive from the default one:

```csharp
/// <summary>
/// Doesn't retry a POST that failed with a 500 (this server may have created the order already),
/// otherwise behaves as the default policy.
/// </summary>
public sealed class CarefulOrderRetryPolicy : DefaultHttpRetryPolicy
{
    public override TimeSpan? GetRetryDelay(HttpAttemptContext failedAttempt)
    {
        if (failedAttempt.Method == "POST" && failedAttempt.Response?.TranslatedStatusCode == 500) return null;
        return base.GetRetryDelay(failedAttempt);
    }
}
```

`GetRetryDelay` returns the wait before the next attempt, or null to stop. It receives everything known about the
failed attempt (section 12.3): the outcome, the response, its rate-limit headers, the attempt number. Set it with
`new HttpRequestOptions { RetryPolicy = new CarefulOrderRetryPolicy() }`.

To change which *network exceptions* are transient, use `TransientExceptionClassifier`. It returns true or false
to decide, or null to keep the default:

```csharp
var options = new HttpRequestOptions
{
    // this host's load balancer resets connections during deployments: always retry on a reset
    TransientExceptionClassifier = ex => ex.InnerException is SocketException socket
        && socket.SocketErrorCode == SocketError.ConnectionReset ? true : (bool?)null
};
```

---

## 8. Timeouts and cancellation

Four mechanisms limit how long a call can take:

| Mechanism | Default | Covers | Reported as |
|---|---|---|---|
| `HttpClient.Timeout` | 100 s | `SendAsync`: the whole response. Streamed methods (`SendAsync<T>`, downloads, forwarding): only until the headers arrive. | `Timeout`, retried |
| `AttemptTimeout` | none | One attempt, from its admission by the throttle to the end of reading the body. | `Timeout`, retried |
| `ReadIdleTimeout` | 60 s | Streamed reads: fails a read that receives no data for this long. Time your own code spends between reads doesn't count. | `Timeout`, retried |
| The call's `CancellationToken` | none | Everything: waiting in the throttle queue, waiting before a retry, the request itself. | `OperationCanceledException`, not retried |

Which to use:

- **API calls:** keep `HttpClient.Timeout` as the upper bound and add `AttemptTimeout` if an attempt should give
  up sooner, so that the retry gets a chance.
- **Large downloads:** `HttpClient.Timeout` stops counting when the headers arrive, so it doesn't cut a long
  download. `ReadIdleTimeout` catches a server that stalls. Add an `AttemptTimeout` only if a download must finish
  within a fixed time.
- **User-facing calls:** pass a `CancellationToken` linked to the user's cancel button or the request's lifetime.

```csharp
var apiOptions = new HttpRequestOptions
{
    AttemptTimeout = TimeSpan.FromSeconds(10),       // one attempt gives up after 10 s...
    Retries = 2                                      // ...and is tried up to 3 times in all
};

using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45)))   // the user waits 45 s at most
{
    HttpResponse response = await Http.SendAsync(
        () => Http.NewRequest(HttpMethod.Get, "https://api.example.com/report"), apiOptions, cts.Token);
}
```

> The total time of a call is roughly *(attempt time + retry wait) × (Retries + 1)*, plus any throttle wait.
> With the defaults (3 retries, a 100 s client timeout) a server that never answers keeps a call busy for about
> 7 minutes. Set `AttemptTimeout` or pass a token when that is too long.

---

## 9. Downloads

### 9.1 To a stream

`DownloadAsync` copies the response body to a stream you open. Your method is called once per attempt that
gets a success status code, and must create or truncate the target; the library disposes the stream.

```csharp
await Http.DownloadAsync(
    () => Http.NewRequest(HttpMethod.Get, "https://files.example.com/export.csv"),
    token => Task.FromResult<Stream>(new FileStream("export.csv", FileMode.Create, FileAccess.Write)));
```

### 9.2 To a file

`DownloadToFileAsync` writes to `<path>.partial` and moves it into place (replacing an existing file) only when the
download has succeeded. A failed download deletes the partial file and leaves an existing file untouched.

```csharp
await Http.DownloadToFileAsync(
    () => Http.NewRequest(HttpMethod.Get, "https://files.example.com/catalog.zip"),
    @"C:\data\catalog.zip");

// through a service of your own
await PartnerApi.Service.DownloadToFileAsync(
    () => Http.NewRequest(HttpMethod.Get, "https://partner.example.com/daily.xml"), "daily.xml");
```

Don't download to the same path from two calls at once: they share the `.partial` file, and all but the first
fail with `FailureKind.Target`.

### 9.3 Download errors vs target errors

- **Network failures while downloading** (a reset, a stall caught by `ReadIdleTimeout`) are retried; the next
  attempt opens the target again from the start.
- **Failures to write the target** (disk full, access denied, an exception from your stream) fail at once with
  `FailureKind.Target` and the original exception as `InnerException`. They are not retried, because a new
  attempt would most likely fail the same way.

For a progress bar, wrap the target stream (see the [recipe](#136-a-large-download-with-progress)).

---

## 10. File forwarding

`ForwardFileAsync` downloads a file from one URL and uploads it to another **in a single streaming pass**: the
download's bytes go straight into the upload request, through a fixed-size buffer. The file is never held in
memory or written to disk, so it works for files of any size.

```csharp
var settings = new ForwardFileSettings("application/pdf", "image/*")
{
    UploadMode = UploadMode.Multipart,
    MultipartFieldName = "document"
};

await Http.ForwardFileAsync(
    () => Http.NewRequest(HttpMethod.Get, "https://supplier.example.com/invoices/2024-117.pdf"),
    () =>
    {
        var upload = new HttpRequestMessage(HttpMethod.Post, "https://archive.example.com/api/documents");
        upload.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TokenStore.Current);
        return upload;
    },
    settings);
```

### 10.1 Settings

| `ForwardFileSettings` property | Default | Meaning |
|---|---|---|
| `AllowedMimeTypes` | empty: any type | The MIME types the download may have. Case-insensitive, parameters (`; charset=...`) ignored, wildcards `type/*` and `*/*`. Also set through the constructor. |
| `DefaultMimeType` | none | The type to assume when the download has no `Content-Type`; must be a concrete type, not a wildcard. Without it, such a download is rejected. |
| `UploadMode` | `Raw` | `Raw`: the file is the whole request body. `Multipart`: the file is one part of a `multipart/form-data` body. |
| `MultipartFieldName` | `"file"` | The form field name of the file part. |
| `MultipartFileName` | none | The file name of the part. None: the download's `Content-Disposition` file name, else the last segment of the download URL, else `"file"`. |
| `DownloadOptions`, `UploadOptions` | none: the service defaults | Request options for each leg. |
| `AllowChunkedTransfer` | true | If the download has no `Content-Length`, upload it with chunked transfer encoding. Off: such a download fails with `InvalidOperationException` (some targets require a length). |

**The upload request** is created by your factory, with the method, URL and headers. In `Raw` mode it must have no
content. In `Multipart` mode it may have a `MultipartFormDataContent` with your other form fields, and the file
part is added to it:

```csharp
Func<HttpRequestMessage> upload = () => new HttpRequestMessage(HttpMethod.Post, "https://archive.example.com/upload")
{
    Content = new MultipartFormDataContent
    {
        { new StringContent("2024"), "year" },
        { new StringContent("supplier-invoices"), "folder" }
    }
};
```

### 10.2 Failures and retries

A failed attempt repeats the **whole** forward (download and upload), because the download stream can be read only
once. The retry decision uses the options of the leg that failed:

| What happened | Reported as | URL in the exception |
|---|---|---|
| The download failed (status code, network) | the download's failure | the download's |
| The download's MIME type is not allowed | `ContentType`, not retried; a text body (an error or login page) is in `Response` | the download's |
| The download broke or stalled while being uploaded | the download's `Network` or `Timeout` failure | the download's |
| The upload failed (status code, network) | the upload's failure | the upload's |

Whether a partly uploaded file stays on the target after a failed attempt depends on the target API.

**Timeouts for large files:** the download's `HttpClient.Timeout` and `AttemptTimeout` cover only waiting for the
download's headers. The transfer itself happens while the upload request is sent, so it is covered by the upload's
`HttpClient.Timeout` (100 s by default!) and the upload options' `AttemptTimeout`. For large files, use a service
whose client has `Timeout = Timeout.InfiniteTimeSpan` and limit the upload with `AttemptTimeout` instead; the
download options' `ReadIdleTimeout` still catches a stalled source.

---

## 11. Throttling

### 11.1 What it does

Every service has a throttle that decides when each request may be sent. It keeps one **budget per key**: a key is
a host (scheme, host and port, e.g. `https://api.example.com`), or a host and an endpoint if a rule narrows it
(section 11.2). Requests to the same key share the budget, whichever code sends them.

Without any configuration the throttle sends everything at once, except when a server asks you to slow down
(section 11.5). With rules, it also enforces limits you set: a rate, a minimum interval, a concurrency limit.
Requests that must wait are queued; retries wait in the same queue for their retry delay.

### 11.2 Rules

```csharp
HttpService.ConfigureThrottling(
    // at most 10 requests a second (bursts of up to 20), 4 at a time, to the whole API
    new HttpThrottleRule("orders-api", baseUrl: "https://api.example.com",
        ratePerSecond: 10, burst: 20, maxConcurrency: 4),

    // the search endpoint is slower: one request every 500 ms
    new HttpThrottleRule("orders-search", baseUrl: "https://api.example.com", pathTemplate: "/orders/search",
        minInterval: TimeSpan.FromMilliseconds(500)),

    // every other host: at most 8 requests at a time (each host has its own budget)
    new HttpThrottleRule("any-host", maxConcurrency: 8));
```

| `HttpThrottleRule` parameter | Meaning |
|---|---|
| `id` | A unique name, written to the logs. |
| `baseUrl` | The host the rule applies to; null: every host (each host still gets its own budget). |
| `pathTemplate` | Narrows the rule to one endpoint (an exact, case-insensitive match of the path template). That endpoint then has a budget of its own. |
| `ratePerSecond` | The average number of requests per second. |
| `burst` | How many requests may go at once before the rate applies; default: the rate rounded up. |
| `minInterval` | The minimum time between two requests. |
| `maxConcurrency` | The maximum number of requests in flight at once. |
| `throttlingCooldown` | The pause after a 429 without instructions (section 11.5); default 1 s, `TimeSpan.Zero` turns it off. |

**The most specific matching rule wins:** an endpoint rule beats a host rule, which beats a rule for any host. A
host without a matching rule gets `HttpThrottleRule.Default`: no limits, the default cooldown.

**Path templates** are derived from the request path by replacing the segments that look like IDs with `{id}`:
numbers, GUIDs, and hexadecimal strings of 16 characters or more. So `/orders/1047/items` becomes
`/orders/{id}/items`, and a rule with `pathTemplate: "/orders/{id}/items"` applies to all such requests.

**Where rules come from:** `ConfigureThrottling(params HttpThrottleRule[])` wraps them in a
`StaticHttpThrottleRuleProvider`. You can also supply an `IHttpThrottleRuleProvider` of your own (e.g. rules from a
configuration file), or combine providers with `CompositeHttpThrottleRuleProvider` (the first one that returns a
rule wins). A provider is called for every attempt, so it must be fast and thread-safe. For a service of your own,
pass the provider to the `HttpService` constructor.

### 11.3 Priorities

When requests are queued, they are admitted by priority (`Interactive`, then `Normal`, then `Background`), then in
order of arrival. Give batch jobs `Background` priority so that requests a user waits for go first:

```csharp
var batch = new HttpRequestOptions { Priority = HttpRequestPriority.Background };
```

### 11.4 Waiting limits and rejection

`MaxThrottleWait` (default 90 s) is how long a request may wait in the queue, counted from when it is ready to go
(after its retry delay). A request that cannot be admitted in time fails with `FailureKind.Throttled`, without
being sent. `ThrottleRejectMode` decides how early:

- **`WhenCertain`** (default): rejected at once only if it certainly cannot make it (a pause, the rate or the
  spacing alone exceed the limit); otherwise it waits, and is rejected when the limit runs out. Never rejects a
  request that would have made it.
- **`WhenLikely`**: also rejected at once if the *expected* wait (including the wait for a free concurrency slot,
  estimated from recent request durations) exceeds the limit. Fails faster, but occasionally rejects a request that
  would have made it. Good for user-facing calls that have a fallback.

A throttle rejection carries the throttle's estimate in `RetryNoSoonerThan`. Use `MaxThrottleWait = null` for
jobs that should wait as long as needed, and `TimeSpan.Zero` for "now or never".

### 11.5 Server signals

The throttle reads the server's instructions from every response, through the key's **advisor**. The default
advisor (`ServerSignalsThrottleAdvisor`) pauses the whole key:

| The server sends | Pause |
|---|---|
| 429 or 503 with `Retry-After` | for the `Retry-After` time |
| any response with no requests left (`RateLimit-Remaining: 0` and a reset time) | until the reset |
| 429 without instructions | for the rule's `throttlingCooldown` (1 s by default) |

Recognized headers: `Retry-After` (seconds or a date); `RateLimit-Limit`, `RateLimit-Remaining`, `RateLimit-Reset`
and their `X-RateLimit-*` and `X-Rate-Limit-*` variants; the structured `RateLimit` header (`limit=`, `remaining=`,
`reset=` or `l=`, `r=`, `t=`); `RateLimit-Policy` (logged only). A reset value is read as seconds from now, or as a
Unix time in seconds or milliseconds when it is that large.

A pause holds back every request to the key, including other operations and retries, until it ends. That is what
keeps a whole application within a server's limits, not only one call.

### 11.6 Custom advisors

For a server with unusual signals, write an advisor. Derive from `ServerSignalsThrottleAdvisor` to keep obeying the
standard instructions:

```csharp
/// <summary>
/// This API never sends rate-limit headers: after a 429, slow down to one request a second for a minute.
/// </summary>
public sealed class SlowDownAfter429Advisor : ServerSignalsThrottleAdvisor
{
    public override HttpThrottleAdvice Advise(HttpAttemptContext attempt, HttpThrottleSnapshot keyState)
    {
        if (attempt.Response?.TranslatedStatusCode == 429)
            return new HttpThrottleAdvice(pauseFor: TimeSpan.FromSeconds(5), ratePerSecond: 1,
                rateValidFor: TimeSpan.FromMinutes(1));

        return base.Advise(attempt, keyState);
    }
}
```

Register it for one host, at startup:

```csharp
HttpService.ConfigureThrottleAdvisor("https://legacy.example.com", new SlowDownAfter429Advisor());
```

(For a service of your own, pass a dictionary of base URL → advisor to the `HttpService` constructor.)

An advisor is called after every successful request and every failure the server is responsible for (a status
code, a timeout, a network or TLS failure). It gets the attempt (section 12.3) and a snapshot of the key's state
(`InFlight`, `QueueLength`, `CurrentRatePerSecond`, `PausedUntilUtc`, `AverageDurationMs`, the rule). It returns
`HttpThrottleAdvice.None` or an advice: a pause, and/or a temporary rate (lower than the rule's) valid for a
time. It is called from many threads and must be fast. An exception thrown by an advisor is written to
`System.Diagnostics.Trace` and ignored.

> The throttle state lives in the service, in one process. Several instances of your application each have their
> own; divide the server's limits between them in the rules.

---

## 12. Logging and diagnostics

### 12.1 Turning it on

Logging is off unless the request options have a `Logger`. With a logger, the library hands it structured data
about every attempt and every operation: what was sent, what came back, how long it took, what the throttle did,
what was decided about retrying. Without one, headers and bodies are not even collected.

```csharp
HttpService.ConfigureDefault(new HttpClientHandler
{
    UseCookies = false,
    AllowAutoRedirect = false,
    AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
}, new HttpRequestOptions { Logger = new JsonLinesHttpLogger("logs/http.jsonl") });
```

Different calls can use different loggers through their options, or none.

### 12.2 Writing a logger

`IHttpLogger` has three members:

| Member | Called |
|---|---|
| `Policy` | Read once per request: what to capture (below); null: the defaults. |
| `LogAttempt(HttpAttemptContext)` | Once for every request sent or rejected by the throttle (each leg of a file forward), after the retry decision. |
| `LogOperation(HttpOperationContext)` | Once per operation, when it ends: success, final failure, cancellation or a programming error. |

The methods are called **synchronously on the thread that ran the request, from many threads at once**. A logger
must be thread-safe and fast: put the data in a queue and write it in the background. An exception thrown by a
logger is written to `System.Diagnostics.Trace` and ignored; it never breaks a call.

**Redaction is the logger's job.** The contexts contain the values as they were sent: `Authorization` headers,
cookies, tokens in query strings, passwords in form bodies. Remove what must not be stored.

`HttpLogPolicy` sets what is captured:

| Property | Default | Meaning |
|---|---|---|
| `SuccessDetailSampleRate` | 0 | The share (0 to 1) of *successful* attempts that get full details (request headers and body, response body). Failed attempts always get them. |
| `MaxBodyChars` | 16384 | The most characters of a request or response body captured; longer text is cut and marked `IsTruncated`. |

A complete logger that writes JSON lines in the background and redacts secrets:

```csharp
/// <summary>
/// Writes one JSON line per attempt and per operation to a file, on a background task.
/// Drops entries (instead of slowing requests down) if the disk can't keep up.
/// </summary>
public sealed class JsonLinesHttpLogger : IHttpLogger, IDisposable
{
    private static readonly HashSet<string> SecretHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Authorization", "Proxy-Authorization", "Cookie", "Set-Cookie", "X-Api-Key"
    };

    private readonly Channel<string> _lines = Channel.CreateBounded<string>(
        new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private readonly Task _writer;

    public JsonLinesHttpLogger(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
        _writer = Task.Run(() => WriteAsync(path));
    }

    /// <summary>
    /// Full details for every failure and for 1 % of successes.
    /// </summary>
    public HttpLogPolicy Policy { get; } = new HttpLogPolicy { SuccessDetailSampleRate = 0.01 };

    public void LogAttempt(HttpAttemptContext attempt)
    {
        _lines.Writer.TryWrite(JsonSerializer.Serialize(new
        {
            type = "attempt",
            operationId = attempt.Operation.OperationId,
            attempt = attempt.Attempt,
            leg = attempt.Leg.ToString(),
            method = attempt.Method,
            host = attempt.Url.BaseUrl,
            endpoint = attempt.Url.PathTemplate,          // the path with IDs replaced: no personal data
            status = attempt.Response?.StatusCode,
            outcome = attempt.Outcome.Kind.ToString(),
            detail = attempt.Outcome.Detail,
            durationMs = attempt.Duration?.TotalMilliseconds,
            throttleWaitMs = attempt.ThrottleWait.TotalMilliseconds,
            nextDelayMs = attempt.NextDelay?.TotalMilliseconds,
            rateLimitRemaining = attempt.Response?.RateLimit?.Remaining,
            requestHeaders = Redact(attempt.Details?.RequestHeaders),
            responseBody = attempt.Details?.ResponseBody?.Text
        }));
    }

    public void LogOperation(HttpOperationContext operation)
    {
        _lines.Writer.TryWrite(JsonSerializer.Serialize(new
        {
            type = "operation",
            operationId = operation.OperationId,
            kind = operation.Kind.ToString(),
            succeeded = operation.Succeeded,
            attempts = operation.Attempts.Count,
            durationMs = operation.Duration?.TotalMilliseconds,
            retryDelayMs = operation.TotalRetryDelay.TotalMilliseconds,
            throttleWaitMs = operation.TotalThrottleWait.TotalMilliseconds
        }));
    }

    public void Dispose()
    {
        _lines.Writer.TryComplete();
        _writer.Wait(TimeSpan.FromSeconds(5));
    }

    private static Dictionary<string, string> Redact(IReadOnlyDictionary<string, IReadOnlyList<string>> headers)
    {
        return headers?.ToDictionary(h => h.Key, h => SecretHeaders.Contains(h.Key) ? "***" : string.Join(", ", h.Value));
    }

    private async Task WriteAsync(string path)
    {
        using (var file = new StreamWriter(path, append: true, Encoding.UTF8))
        {
            while (await _lines.Reader.WaitToReadAsync())
            {
                while (_lines.Reader.TryRead(out var line)) await file.WriteLineAsync(line);
                await file.FlushAsync();
            }
        }
    }
}
```

### 12.3 What the contexts contain

**`HttpOperationContext`**, one per call:

| Property | Contents |
|---|---|
| `OperationId` | A unique id, shared by all attempts of the call. |
| `Kind` | `Send`, `SendCustom` (`SendAsync<T>`), `Download` or `Forward`. |
| `StartedUtc`, `Duration` | When the call started and how long it took in total. |
| `Succeeded` | true or false once the call has ended. |
| `Attempts`, `LastAttempt` | All attempts, in order. |
| `TotalRetryDelay`, `TotalThrottleWait` | Time spent waiting before retries and in the throttle queue. |

**`HttpAttemptContext`**, one per request sent (or rejected by the throttle):

| Group | Properties |
|---|---|
| What was sent | `Attempt` (0 = the first try), `Leg` (`Single`, or `Download`/`Upload` of a forward), `Method`, `Url` (`Url`, `BaseUrl`, `Path`, `PathTemplate`, `Query`), `IsIdempotent`, `Options`, `Priority`, `NotBefore` (the retry delay), `StartedUtc` |
| Throttle | `ThrottleKey`, `ThrottleRuleId`, `ThrottleWait`, `ThrottleState` (a snapshot of the key at admission), `ThrottleEstimate` (for a rejection: the lower bound and expected wait, the reason) |
| Timing | `SentUtc`, `TimeToHeaders`, `Duration` |
| Response | `Response`: `StatusCode`, `TranslatedStatusCode`, `ReasonPhrase`, `HttpVersion`, `ContentType`, `ContentLength`, `RateLimit` (`Limit`, `Remaining`, `ResetUtc`, `RetryAfter`, `Policy`), `Headers`, `Cookies`, `DeletedCookies`; `ErrorResponse` (the error body) |
| Result | `Outcome`: `Kind`, `IsSuccess`, `IsTransient`, `BlamesServer`, `Exception`, `Detail`, `Cause` (for an interrupted upload: the download attempt); `NextDelay` (the wait before the retry, null: no retry) |
| Details | `Details` (failed attempts, and sampled successes): `RequestHeaders`, `RequestCookies`, `RequestBody`, `ResponseBody` |

A captured body (`HttpBodyInfo`) has a `Kind`:

- `Text` and `Form`: the text, cut at `MaxBodyChars`.
- `Multipart`: a list of `Parts`; text fields with their text, file parts as placeholders with the name, file
  name, type and length.
- `Placeholder`: a stream or binary body that is never read for logging (a forwarded file, a download).
- `None`: no body.

The outcome kinds are those of `HttpException.FailureKind` (section 7.2), plus `Success`, `Cancelled` and
`Interrupted` (an upload stopped because its download broke).

---

## 13. Recipes

### 13.1 An API client

A typed client for a JSON API with a bearer token. It uses the default service (configured at startup), keeps its
options in a static field, and reads JSON straight from the response stream.

```csharp
public sealed class Order
{
    public int Id { get; set; }
    public string Item { get; set; }
    public int Quantity { get; set; }
}

public sealed class OrdersClient
{
    private const string BaseUrl = "https://api.example.com";
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    private static readonly HttpRequestOptions Options = new HttpRequestOptions
    {
        Retries = 2,
        AttemptTimeout = TimeSpan.FromSeconds(15),
        Priority = HttpRequestPriority.Interactive
    };

    private readonly IHttpService _http;
    private readonly Func<string> _getToken;

    /// <param name="http">HttpService.Default in production, a test double in tests</param>
    /// <param name="getToken">returns the current access token (called for every attempt)</param>
    public OrdersClient(IHttpService http, Func<string> getToken)
    {
        _http = http;
        _getToken = getToken;
    }

    public Task<Order> GetAsync(int id, CancellationToken ct = default)
    {
        return _http.SendAsync(() => Request(HttpMethod.Get, $"/orders/{id}"), ReadJsonAsync<Order>, Options, ct);
    }

    public Task<Order> CreateAsync(Order order, CancellationToken ct = default)
    {
        return _http.SendAsync(() => Request(HttpMethod.Post, "/orders", order), ReadJsonAsync<Order>, Options, ct);
    }

    private HttpRequestMessage Request(HttpMethod method, string path, object body = null)
    {
        var request = new HttpRequestMessage(method, BaseUrl + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _getToken());
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (null != body)
            request.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
        return request;
    }

    private static async Task<T> ReadJsonAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        using (var stream = await response.Content.ReadAsStreamAsync())
        {
            return await JsonSerializer.DeserializeAsync<T>(stream, Json, ct);
        }
    }
}
```

In the application: `var orders = new OrdersClient(HttpService.Default, () => TokenStore.Current);`, created once
and shared.

### 13.2 A session with cookies

The library doesn't keep cookies for you (the default service has no cookie container, so sessions of different
users never mix). Keep them per session and merge the server's changes after every response:

```csharp
public sealed class ShopSession
{
    private static readonly HttpRequestOptions AcceptRedirects = new HttpRequestOptions
    {
        ExpectedOkStatusCodes = new[] { HttpStatusCode.OK, HttpStatusCode.Found, HttpStatusCode.SeeOther }
    };

    private readonly Dictionary<string, string> _cookies = new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly object _lock = new object();

    public async Task LoginAsync(string user, string password)
    {
        var response = await Http.SendAsync(() =>
        {
            var request = Http.NewRequest(HttpMethod.Post, "https://shop.example.com/login").AddCookies(Cookies());
            request.Content = new Dictionary<string, string> { ["user"] = user, ["password"] = password }
                .ToFormUrlEncodedContent();
            return request;
        }, AcceptRedirects);                       // a successful login usually redirects

        Remember(response);
        if (!_cookies.ContainsKey("session")) throw new InvalidOperationException("Login failed.");
    }

    public async Task<string> GetPageAsync(string url)
    {
        var response = await Http.SendAsync(() => Http.NewRequest(HttpMethod.Get, url).AddCookies(Cookies()));
        Remember(response);
        return response.Response;
    }

    private Dictionary<string, string> Cookies()
    {
        lock (_lock) return new Dictionary<string, string>(_cookies);
    }

    private void Remember(HttpResponse response)
    {
        lock (_lock) response.MergeCookiesInto(_cookies);
    }
}
```

### 13.3 A polite crawler

Fetch many pages of a site without overloading it: a rate limit and a concurrency limit for the host (in the
startup configuration), background priority, and no limit on waiting.

```csharp
public static class CatalogCrawler
{
    // in the startup configuration (section 3.2), with the other rules:
    public static readonly HttpThrottleRule Rule = new HttpThrottleRule("catalog-crawl",
        baseUrl: "https://catalog.example.com", ratePerSecond: 2, burst: 1, maxConcurrency: 2);

    private static readonly HttpRequestOptions CrawlOptions = new HttpRequestOptions
    {
        Priority = HttpRequestPriority.Background,     // interactive requests to the host go first
        MaxThrottleWait = null,                        // wait as long as the rate requires
        Retries = 5
    };

    public static async Task<Dictionary<string, string>> CrawlAsync(IEnumerable<string> urls, CancellationToken ct)
    {
        var pages = new ConcurrentDictionary<string, string>();

        // queue everything at once: the throttle sends 2 a second, 2 at a time
        await Task.WhenAll(urls.Select(async url =>
        {
            try
            {
                var response = await Http.SendAsync(() => Http.NewRequest(HttpMethod.Get, url), CrawlOptions, ct);
                pages[url] = response.Response;
            }
            catch (HttpException ex)
            {
                Trace.TraceWarning($"Skipped {url}: {ex.FailureKind} {ex.Status}");
            }
        }));

        return new Dictionary<string, string>(pages);
    }
}
```

`HttpService.ConfigureThrottling` replaces all rules of the default service, so register crawler rules together
with the others at startup: `HttpService.ConfigureThrottling(CatalogCrawler.Rule, ...)`.

### 13.4 An API that throttles you

The server answers 429 when you are too fast, sometimes with `Retry-After`, sometimes a 403 with a "quota" message.
Translate its signals to 429 (section 5.7); the throttle then pauses the host for everyone and retries wait for the
pause. When even the retries can't get through, `RetryNoSoonerThan` tells the caller when to try again.

```csharp
public static class ReportsApi
{
    private static readonly HttpRequestOptions Options = new HttpRequestOptions
    {
        StatusCodeTranslations = new Dictionary<HttpStatusCode, HttpStatusCode>
        {
            [HttpStatusCode.Forbidden] = (HttpStatusCode)429     // this API's "quota exceeded"
        },
        Retries = 4,
        MaxRetryDelay = TimeSpan.FromMinutes(2),                 // accept waits of up to 2 minutes
        MaxThrottleWait = TimeSpan.FromMinutes(3)
    };

    public static async Task<string> GetReportAsync(string id)
    {
        try
        {
            var response = await Http.SendAsync(
                () => Http.NewRequest(HttpMethod.Get, $"https://reports.example.com/api/reports/{id}"), Options);
            return response.Response;
        }
        catch (HttpException ex) when (ex.TranslatedStatus == 429 || ex.FailureKind == HttpFailureKind.Throttled)
        {
            throw new QuotaExceededException(ex.RetryNoSoonerThan ?? TimeSpan.FromMinutes(5), ex);
        }
    }
}

public sealed class QuotaExceededException : Exception
{
    public QuotaExceededException(TimeSpan retryAfter, Exception inner)
        : base($"The reports quota is used up; try again in {retryAfter.TotalSeconds:0} s.", inner)
    {
        RetryAfter = retryAfter;
    }

    public TimeSpan RetryAfter { get; }
}
```

The 403 is translated with the fixed map because a status code translator only sees successful responses. If a
403 can also mean "no access" on this API, keep it out of the map and recognize the quota message in your catch
block (`ex.Response`); the throttle then doesn't pause the host for it, so set a rule (section 11.2) that keeps you
under the quota.

### 13.5 Forwarding an external file to storage

Copy files from a supplier's server to your document store, of any size, with timeouts that suit large files. The
forward uses a service of its own (created once) whose client has no overall timeout; the upload's
`AttemptTimeout` limits each transfer instead, and the download's `ReadIdleTimeout` catches a stalled source.

```csharp
public static class DocumentImport
{
    private static readonly HttpService LargeFiles = new HttpService(
        new HttpClient(new SocketsHttpHandler
        {
            UseCookies = false,
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        })
        { Timeout = System.Threading.Timeout.InfiniteTimeSpan });

    private static readonly ForwardFileSettings Settings = new ForwardFileSettings("application/pdf", "image/*")
    {
        DefaultMimeType = "application/pdf",
        UploadMode = UploadMode.Multipart,
        MultipartFieldName = "document",
        DownloadOptions = new HttpRequestOptions { ReadIdleTimeout = TimeSpan.FromSeconds(30), Retries = 3 },
        UploadOptions = new HttpRequestOptions { AttemptTimeout = TimeSpan.FromMinutes(30), Retries = 1 }
    };

    public static async Task ImportAsync(string sourceUrl, string folder, CancellationToken ct)
    {
        try
        {
            await LargeFiles.ForwardFileAsync(
                () => Http.NewRequest(HttpMethod.Get, sourceUrl),
                () =>
                {
                    var upload = new HttpRequestMessage(HttpMethod.Post, "https://docs.example.com/api/files")
                    {
                        Content = new MultipartFormDataContent { { new StringContent(folder), "folder" } }
                    };
                    upload.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TokenStore.Current);
                    return upload;
                },
                Settings, ct);
        }
        catch (HttpException ex) when (ex.FailureKind == HttpFailureKind.ContentType)
        {
            // the supplier sent something else, usually an error or login page: ex.Response has its text
            throw new InvalidDataException($"{sourceUrl} is not a document: {ex.Response}", ex);
        }
    }
}
```

`ex.Url` tells which side failed: the supplier's URL or the document store's.

### 13.6 A large download with progress

Wrap the target stream to count the bytes written:

```csharp
/// <summary>
/// A write-only stream that passes everything to another stream and reports the bytes written.
/// </summary>
public sealed class ProgressStream : Stream
{
    private readonly Stream _inner;
    private readonly IProgress<long> _progress;
    private long _written;

    public ProgressStream(Stream inner, IProgress<long> progress)
    {
        _inner = inner;
        _progress = progress;
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => _written;
    public override long Position { get => _written; set => throw new NotSupportedException(); }

    public override void Write(byte[] buffer, int offset, int count)
    {
        _inner.Write(buffer, offset, count);
        Report(count);
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        await _inner.WriteAsync(buffer, cancellationToken);
        Report(buffer.Length);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => WriteAsync(new ReadOnlyMemory<byte>(buffer, offset, count), cancellationToken).AsTask();

    public override void Flush() => _inner.Flush();
    public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) _inner.Dispose();
        base.Dispose(disposing);
    }

    private void Report(int count)
    {
        _written += count;
        _progress?.Report(_written);
    }
}
```

```csharp
var progress = new Progress<long>(bytes => Console.Write($"\r{bytes / 1024 / 1024} MB"));
var options = new HttpRequestOptions { ReadIdleTimeout = TimeSpan.FromSeconds(30), Retries = 5 };

await Http.DownloadAsync(
    () => Http.NewRequest(HttpMethod.Get, "https://files.example.com/dataset.zip"),
    token => Task.FromResult<Stream>(new ProgressStream(
        new FileStream("dataset.zip", FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true),
        progress)),
    options);
```

After a failed attempt the next one opens a new target, so the progress starts again from zero. (Unlike
`DownloadToFileAsync`, this writes straight to the final file: on a final failure, delete it yourself.)

---

## 14. Testing your code

### 14.1 Depend on IHttpService

Code that takes an `IHttpService` (like `OrdersClient` in section 13.1) can be tested with a service built on a
fake handler; the production code passes `HttpService.Default`. A fake handler answers from a script instead of the
network:

```csharp
public sealed class ScriptedHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, int, HttpResponseMessage> _respond;
    private int _count;

    public ScriptedHandler(Func<HttpRequestMessage, int, HttpResponseMessage> respond) => _respond = respond;

    public int Count => _count;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        return Task.FromResult(_respond(request, Interlocked.Increment(ref _count)));
    }
}
```

```csharp
// a test (xUnit + FluentAssertions): the first attempt gets a 503, the retry succeeds
var handler = new ScriptedHandler((request, number) => number == 1
    ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
    : new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent("{\"id\":42,\"item\":\"book\",\"quantity\":2}", Encoding.UTF8, "application/json")
    });
var service = new HttpService(new HttpClient(handler));     // one per test is fine in tests
var client = new OrdersClient(service, () => "test-token");

var order = await client.GetAsync(42);

order.Item.Should().Be("book");
handler.Count.Should().Be(2);
```

Notes for tests:

- **A new service per test** keeps tests independent (the singleton rule is about production).
- **Retries wait 1 s, 2 s...** by default. In tests, use `Retries = 0`, or a retry policy that returns a few
  milliseconds.
- **Tests that use `HttpService.Default`** (through the static `Http` methods) share it. Put them in one test
  collection that doesn't run in parallel, and reconfigure the default in each test.

### 14.2 More

- **Wire-level tests:** [WireMock.Net](https://github.com/WireMock-Net/WireMock.Net) runs a real HTTP server inside
  the test process, for status codes, headers, delays and checking what was sent.
- **The library's own tests** (`A5Soft.Http.Tests`) show both approaches, including bodies that stall or break off.
- **Smoke tests** (`A5Soft.Http.SmokeTests`) run the library against a public httpbin service
  (`https://httpbingo.org`) or a local one (`docker run -p 8080:8080 mccutchen/go-httpbin`).

---

## 15. Known limitations

### 15.1 deflate on .NET 5

"deflate" content encoding exists in two variants: zlib-wrapped (what the HTTP standard means, and what most servers
send) and raw. .NET 5's automatic decompression reads the raw variant only, so a zlib-wrapped deflate response
fails with `InvalidDataException`: *"The archive entry was compressed using an unsupported compression method."*
.NET 6 and later read the zlib variant, and fail on servers that send raw deflate instead.

Since `Http.NewRequest` and the built-in default service both ask for deflate, a server that prefers deflate to gzip
breaks requests on .NET 5. Most servers prefer gzip, so this is rare.

**Workaround:** ask for gzip only. Configure the default service with a handler that decompresses only gzip (it
then doesn't add `deflate` to requests), and remove `deflate` from requests made by `Http.NewRequest`:

```csharp
public static class GzipOnly
{
    /// <summary>
    /// Call once at startup, instead of configuring a handler with GZip | Deflate.
    /// </summary>
    public static void ConfigureDefault(IHttpRequestOptions defaultOptions = null)
    {
        HttpService.ConfigureDefault(new SocketsHttpHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        }, defaultOptions);
    }

    /// <summary>
    /// <see cref="Http.NewRequest"/> without "deflate" in Accept-Encoding.
    /// </summary>
    public static HttpRequestMessage NewRequest(HttpMethod method, string url)
    {
        var request = Http.NewRequest(method, url);
        foreach (var deflate in request.Headers.AcceptEncoding
            .Where(e => string.Equals(e.Value, "deflate", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            request.Headers.AcceptEncoding.Remove(deflate);
        }
        return request;
    }
}
```

Then use `GzipOnly.NewRequest` wherever you would use `Http.NewRequest`. A server that sends deflate although it
wasn't asked for (such as httpbin's `/deflate` test endpoint) still fails.

### 15.2 Other limitations

- **A type name clash on .NET 5+.** `System.Net.Http.HttpRequestOptions` (since .NET 5) and
  `A5Soft.Http.HttpRequestOptions` clash in files that import both namespaces; add
  `using HttpRequestOptions = A5Soft.Http.HttpRequestOptions;` (section 1). Code inside a namespace that starts with
  `A5Soft.Http` is not affected.
- **The handler must decompress.** Requests made by `Http.NewRequest` ask for compressed responses; a handler
  without automatic decompression delivers compressed bytes (section 3.3).
- **Code page encodings are not registered.** Responses in `windows-125x` and similar charsets need
  `Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)` at startup, or `ResponseEncoding` (section 6.2).
- **No automatic redirects or cookies** with the built-in default service: by design (section 5.6, 13.2).
  Configure a handler with `AllowAutoRedirect = true` if you want redirects followed.
- **Error bodies are read up to 1 MB.** `HttpException.Response` holds at most the first megabyte of an error
  response; the exception message, at most `MaxErrorResponseLength` characters.
- **Throttling is per process.** Several instances of an application don't share a throttle (section 11.6).
- **Request options are not merged.** Options passed to a call replace the service defaults entirely (section 4).
- **DNS changes** are picked up only if connections are recycled: on .NET 5+ use a `SocketsHttpHandler` with
  `PooledConnectionLifetime` (section 3.2). The built-in default service does the equivalent only on Mono.
