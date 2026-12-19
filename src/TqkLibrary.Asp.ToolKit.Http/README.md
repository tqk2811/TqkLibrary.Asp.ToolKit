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
- One identity per batch: items never carry `Authorization`/`Cookie` (the batch request does); `Add` throws when a
  request has one that differs from the batch's own. Use separate batches for different users.
- Stream items (a non-JSON request body, or `AsStream()`) are moved to the END of the batch, after every JSON item,
  keeping their relative order, so they run after JSON items added later.
- JSON items are read by `SendAsync`; stream items are read forward-only: read a stream to end or dispose it
  before reading a later item (otherwise `InvalidOperationException`), and use `GetResultAsync` for items after it.
- If the connection breaks inside a part, that item and every later one fail.
- `BatchResult` owns the response: dispose it. `RequestBuilder.ToBatchPart(id)` exports a request without sending it;
  `Batch.Wire` (`ApplicationHttpContent`, `MultipartMixedWriter`, `MultipartMixedReader`, `ApplicationHttpReader`) is
  the streaming wire format shared with the server.

### Generated contract client

The package ships a source generator (no extra package). Declare a partial client class for a contract interface
(attributes from `TqkLibrary.Asp.ToolKit.Contracts`, shared with the server controller):

```csharp
[ApiRoute("api/products")]
public interface IProductApi
{
    [ApiGet("{id}")] Task<ProductDto> GetAsync(int id, CancellationToken cancellationToken = default);
    [ApiPost, ApiStatusCode(201)] Task<ProductDto> CreateAsync(CreateProductRequest request);
    [ApiDelete("{id}")] Task DeleteAsync(int id);
    [ApiGet("{id}/file")] Task<Stream> DownloadAsync(int id);
}

[GenerateApiClient(typeof(IProductApi))]            // TqkLibrary.Asp.ToolKit.Http.Attributes
public partial class ProductClient : BaseApi        // any BaseApi subclass, e.g. Integration's ApiBase
{
    public ProductClient(HttpClient httpClient) : base(httpClient) { }
}

ProductDto p = await client.GetAsync(1, ct);        // generated IProductApi implementation

BatchBuilder batch = client.Batch();                // generated request factories: same name without "Async"
BatchResultHandle<ProductDto> get = batch.Add(client.Requests.Get(1));
BatchVoidResultHandle delete = batch.Add(client.Requests.Delete(2));
BatchStreamHandle file = batch.Add(client.Requests.Download(3));   // moved to the end of the batch
await using BatchResult result = await batch.SendAsync(ct);
```

- Binding follows the contract rules: route values (escaped; `{*path}` keeps `/`; `{id?}` may be null), query
  (collections repeat the key, null skipped), `[ApiFromHeader]`, one JSON body or a `Stream` body (the caller keeps
  owning the stream). `CancellationToken` is passed to the call.
- `client.Requests.Xxx(...)` returns `ApiRequest<T>` / `ApiVoidRequest` / `ApiStreamRequest` (namespace `Requests`):
  `ExecuteAsync(ct)` sends it alone, `batch.Add(request)` (`Requests.Helpers.ApiRequestBatchExtensions`) returns the
  typed handle, `request.Builder` adds headers before sending.
- A method the class already declares with the same signature is not generated (its factory still is). Several
  `[GenerateApiClient]` on one class implement several contracts; inherited interfaces are implemented too.
- Contract mistakes are compile errors `TQKHTTP001`-`TQKHTTP009` (same rules as `ApiContractReader`); limits of the
  generated client: `TQKHTTP010` (`Task<Stream>` only, not a subtype), `TQKHTTP011` (complex query/header/route
  parameter), `TQKHTTP012` (ref/out), `TQKHTTP013`-`015` (class must be partial, derive from `BaseApi`, top-level,
  non-generic), `TQKHTTP016` (custom HTTP method attribute).
- `Task<T>` with `data` missing throws `ApiException` for reference types (value types get `default`).

## Links

- Source and issues: [https://github.com/tqk2811/TqkLibrary.Asp.ToolKit](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit)
- Design (Vietnamese): [ContractHttpDesign-vi.md](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/Docs/designs/ContractHttpDesign-vi.md)
