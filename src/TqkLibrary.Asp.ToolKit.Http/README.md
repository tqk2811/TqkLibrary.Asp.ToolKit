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

- One request, one `application/http` part per item (`Content-ID: <id>`). Items are **independent**: the batch gives
  no order or dependency between them (the server runs them concurrently) and nothing is atomic. Operations that
  depend on each other (upload a file, then attach metadata to it) must be separate calls.
- One identity per batch: items never carry `Authorization`/`Cookie` (the batch request does); `Add` throws when a
  request has one that differs from the batch's own, and `SendAsync` checks again (the token may have changed after
  `Add`). Headers added later by `OnBeforeRequestAsync` or a `CookieContainer` are not visible to that check; the
  server rejects such parts anyway. Use separate batches for different users.
- Upload items (a streamed request body) are sent at the END of the request, in Add order; every other item keeps
  its Add order. The server answers in its own order (finished parts as they finish, held downloads usually last),
  and parts are matched to handles by `Content-ID`. Example: Add 1 upload, 2 JSON, 3 download, 4 JSON → request
  2, 3, 4, 1 → response 2, 4, 1 in the order they finished, then 3.
- `SendAsync` reads the JSON parts that arrive before the first download, so their `GetResult()` works right away,
  in any order. Downloads are forward-only among themselves: read the current one to end, dispose it, or `Skip()` it
  before opening the next (otherwise `InvalidOperationException`); `GetResultAsync` reads up to a JSON part that comes
  after a download once the download was passed. JSON parts are buffered (`MaxBufferedPartSize`, default 32 MiB);
  download parts never are.
- Disposing a download before its end drains the rest only when later items are still unread, at most
  `MaxDrainBytes` (default 1 MiB); past that the rest of the batch is dropped and every unread item fails. `Skip()`
  of a download drains at most `MaxDrainBytes` too, with the same result past it.
- Cancelling `GetResultAsync`/`OpenAsync` while it waits between parts (or inside a part head) leaves the batch
  readable; cancelling while a JSON body is being read fails every unread item (the connection state is unknown).
  On HTTP/1.1, `HttpClient` may also close the connection on cancellation, which then fails the rest.
- `BatchResult` is not thread-safe: two reads at once throw `InvalidOperationException`.
- `OnBeforeRequestAsync`/`OnAfterRequestAsync` run once for the batch request, not per item.
- If the connection breaks inside a part, that item and every unread one fail.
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

ProductClientBatch batch = client.Batch();          // generated typed batch: same names without "Async"
BatchResultHandle<ProductDto> get = batch.Get(1);
BatchVoidResultHandle delete = batch.Delete(2);
BatchStreamHandle file = batch.Download(3);
await using BatchResult result = await batch.SendAsync(ct);
ProductDto first = get.GetResult();
```

- Binding follows the contract rules: route values (escaped; `{*path}` keeps `/`; `{id?}` may be null), query
  (collections repeat the key, null skipped), `[ApiFromHeader]`, one JSON body or a `Stream` body (the caller keeps
  owning the stream). `CancellationToken` is passed to the call.
- The public API is the contract methods (`client.XxxAsync(...)`, one call) and the typed batch
  (`client.Batch()` returns `XxxBatch : BatchBuilder`; each method adds the item and returns its handle; `Add(...)`
  stays available for requests built by hand). The request factories behind both are hidden (internal). To add
  headers to one call, build it with `CreateRequest()`.
- A method the class already declares with the same signature, or implements explicitly, is not generated (the typed
  batch still has it). Several `[GenerateApiClient]` on one class (also on different partial declarations) implement
  several contracts; inherited interfaces are implemented too.
- Contract mistakes are compile errors `TQKHTTP001`-`TQKHTTP009` (same rules as `ApiContractReader`); limits of the
  generated client: `TQKHTTP010` (`Task<Stream>` only, not a subtype), `TQKHTTP011` (complex query/header/route
  parameter), `TQKHTTP012` (ref/out), `TQKHTTP013`-`015` (class must be partial, derive from `BaseApi`, top-level,
  non-generic), `TQKHTTP016` (custom HTTP method attribute), `TQKHTTP017` (two operations map to the same batch
  method: same name without `Async`, same parameter types without `CancellationToken`), `TQKHTTP018` (the same method
  in two contracts with a different route). Warnings: `TQKHTTP019` (the class has its own `Batch` member: no typed
  `Batch()` accessor, create `XxxBatch` directly), `TQKHTTP020` (an operation named like a `BatchBuilder` member such
  as `CountAsync`: no batch method for it).
- Route values `.` and `..` (also as a catch-all segment) throw `ArgumentException`: they would change the path.
- `Task<T>` with `data` missing throws `ApiException` for reference types (value types get `default`).

## Links

- Source and issues: [https://github.com/tqk2811/TqkLibrary.Asp.ToolKit](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit)
- Design (Vietnamese): [ContractHttpDesign-vi.md](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/Docs/designs/ContractHttpDesign-vi.md)
