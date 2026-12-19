# TqkLibrary.Asp.ToolKit.Http

**English** · [Tiếng Việt](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/src/TqkLibrary.Asp.ToolKit.Http/README-vi.md)

HTTP API client for the `TqkLibrary.Asp.ToolKit.ViewModels` envelope (replaces the external `TqkLibrary.Http`).

## Install

```
dotnet add package TqkLibrary.Asp.ToolKit.Http
```

## Usage

```csharp
public sealed class ProductApi(HttpClient httpClient) : BaseApi(httpClient)
{
    public Task<ProductDto> GetAsync(int id, CancellationToken ct = default)
        => Build().WithUrlGet($"api/products/{id}").ExecuteApiAsync<ProductDto>(ct);
}

try { var product = await api.GetAsync(1); }
catch (ApiException ex) when (ex.ApiError?.Code == "PRODUCT_NOT_FOUND") { /* ex.RequestId */ }
```

- `BaseApi`: `Build()` / public `CreateRequest()`, `SetBearerToken`, JSON options (System.Text.Json web defaults, nulls ignored when writing; same as `ViewModels.AspNetCore`).
- `RequestBuilder`: `WithUrlGet/WithUrl/WithUrlPostJson/WithJsonBody/WithHeader...`, `ExecuteAsync<T>`; `UrlBuilder` for queries.
- `Extensions.RequestBuilderApiExtensions`: `ExecuteApiAsync<T>` (returns `data`), `ExecuteApiResponseAsync<T>` (envelope), `ExecuteApiVoidAsync`.
- `ApiException` / `ApiException<T>`: status, request, raw body; `ApiError` and `RequestId` when the body is an `ApiErrorResponse` (`RequestId` falls back to `X-Request-Id`).
- `CookieHandler`, `RedirectHandler`, `ToFormUrlEncodedContent()`, `GetRetryAfter()`.

### HTTP/2

Requests ask for HTTP/2 by default (`BaseApi.HttpVersion` 2.0, `HttpVersionPolicy.RequestVersionOrLower`): over
`https://` ALPN picks HTTP/2 when the server offers it, otherwise HTTP/1.1. Plain `http://` stays HTTP/1.1 (.NET does
not try h2c); call `UseHttp2Cleartext()` for internal services whose Kestrel endpoint speaks HTTP/2 without TLS.
For concurrency just `await Task.WhenAll(...)` normal calls: HTTP/2 multiplexes them on one connection.

### Batch (`multipart/mixed`)

```csharp
BatchBuilder batch = api.Batch();                       // POST api/$batch (BaseApi.BatchPath)
var product = batch.Add(api.CreateRequest().WithUrlGet("api/products/1")).As<ProductDto>();
var deleted = batch.Add(api.CreateRequest().WithUrl("api/products/2", HttpMethod.Delete)).AsVoid();
var file = batch.Add(api.CreateRequest().WithUrlGet("api/files/3")).AsStream();
await using BatchResult result = await batch.SendAsync(ct); // batch-level error throws here
ProductDto p = product.GetResult();                     // item error throws ApiException here
deleted.GetResult();
await using Stream stream = await file.OpenAsync(ct);   // bound to the connection
```

- One request, one `application/http` part per item (`Content-ID: <id>`); the server runs them in wire order, not atomically.
- Stream items (a non-JSON request body, or `AsStream()`) are moved to the END of the batch, after every JSON item,
  keeping their relative order, so they run after JSON items added later.
- JSON items are read by `SendAsync`; stream items are read forward-only: read a stream to end or dispose it
  before reading a later item (otherwise `InvalidOperationException`), and use `GetResultAsync` for items after it.
- If the connection breaks inside a part, that item and every later one fail.
- `BatchResult` owns the response: dispose it. `RequestBuilder.ToBatchPart(id)` exports a request without sending it;
  `Batch.Wire` (`ApplicationHttpContent`, `MultipartMixedWriter`, `MultipartMixedReader`, `ApplicationHttpReader`) is
  the streaming wire format shared with the server.

## Links

- Source and issues: [https://github.com/tqk2811/TqkLibrary.Asp.ToolKit](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit)
- Design (Vietnamese): [ContractHttpDesign-vi.md](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/Docs/designs/ContractHttpDesign-vi.md)
